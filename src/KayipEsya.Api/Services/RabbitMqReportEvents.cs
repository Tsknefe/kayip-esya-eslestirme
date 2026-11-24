using System.Text.Json;
using KayipEsya.Api.Data;
using Microsoft.EntityFrameworkCore;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace KayipEsya.Api.Services;

public sealed record ReportChangedEvent(Guid ReportId);

// Prototype publisher: publishing occurs AFTER the database commit.
// For guaranteed delivery, the later transactional-outbox implementation is required.
public sealed class RabbitMqReportPublisher(
    IConfiguration configuration, ILogger<RabbitMqReportPublisher> logger) : IAsyncDisposable
{
    private readonly SemaphoreSlim _connectionGate = new(1, 1);
    private IConnection? _connection;
    private bool Enabled => configuration.GetValue<bool>("RabbitMq:Enabled");
    private string QueueName => IntegrationNames.QueueName(configuration);

    private ConnectionFactory Factory() => new()
    {
        HostName = configuration["RabbitMq:Host"] ?? "127.0.0.1",
        Port = configuration.GetValue<int?>("RabbitMq:Port") ?? 5673,
        UserName = configuration["RabbitMq:Username"] ?? "localdev",
        Password = configuration["RabbitMq:Password"] ??
            throw new InvalidOperationException("RabbitMq:Password is required."),
        AutomaticRecoveryEnabled = true
    };

    private async Task<IConnection> ConnectionAsync(CancellationToken ct)
    {
        await _connectionGate.WaitAsync(ct);
        try
        {
            if (_connection is not null && _connection.IsOpen) return _connection;
            if (_connection is not null) await _connection.DisposeAsync();
            _connection = await Factory().CreateConnectionAsync(ct);
            return _connection;
        }
        finally { _connectionGate.Release(); }
    }

    public async Task PublishChangedAsync(Guid reportId, CancellationToken ct)
    {
        if (!Enabled) return;
        using var span = ApiTelemetry.Activities.StartActivity(
            "rabbitmq.publish.report_changed", System.Diagnostics.ActivityKind.Producer);
        span?.SetTag("messaging.system", "rabbitmq");
        span?.SetTag("messaging.destination.name", QueueName);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(4));
            var connection = await ConnectionAsync(timeout.Token);
            await using var channel = await connection.CreateChannelAsync(
                cancellationToken: timeout.Token);
            await channel.QueueDeclareAsync(QueueName, durable: true,
                exclusive: false, autoDelete: false, arguments: null,
                cancellationToken: timeout.Token);
            var bytes = JsonSerializer.SerializeToUtf8Bytes(new ReportChangedEvent(reportId));
            await channel.BasicPublishAsync(exchange: "", routingKey: QueueName,
                mandatory: true,
                basicProperties: new BasicProperties { ContentType = "application/json", DeliveryMode = DeliveryModes.Persistent },
                body: bytes, cancellationToken: timeout.Token);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "RabbitMQ publish failed for report {ReportId}; database write remains committed.", reportId);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_connection is not null) await _connection.DisposeAsync();
        _connectionGate.Dispose();
    }
}

public sealed class RabbitMqIndexWorker(
    IConfiguration configuration, IServiceScopeFactory scopes,
    ILogger<RabbitMqIndexWorker> logger) : BackgroundService
{
    private string QueueName => IntegrationNames.QueueName(configuration);
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue<bool>("RabbitMq:Enabled")) return;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var factory = new ConnectionFactory
                {
                    HostName = configuration["RabbitMq:Host"] ?? "127.0.0.1",
                    Port = configuration.GetValue<int?>("RabbitMq:Port") ?? 5673,
                    UserName = configuration["RabbitMq:Username"] ?? "localdev",
                    Password = configuration["RabbitMq:Password"] ??
                        throw new InvalidOperationException("RabbitMq:Password is required."),
                    AutomaticRecoveryEnabled = true
                };
                await using var connection = await factory.CreateConnectionAsync(stoppingToken);
                await using var channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);
                await channel.QueueDeclareAsync(QueueName, durable: true,
                    exclusive: false, autoDelete: false, arguments: null,
                    cancellationToken: stoppingToken);

                using (var scope = scopes.CreateScope())
                {
                    var search = scope.ServiceProvider.GetRequiredService<ElasticsearchReportIndex>();
                    if (search.Enabled)
                    {
                        await search.EnsureIndexAsync(stoppingToken);
                        await search.ReindexExistingAsync(stoppingToken);
                    }
                }

                var consumer = new AsyncEventingBasicConsumer(channel);
                consumer.ReceivedAsync += async (_, ea) =>
                {
                    using var span = ApiTelemetry.Activities.StartActivity(
                        "rabbitmq.process.report_changed", System.Diagnostics.ActivityKind.Consumer);
                    span?.SetTag("messaging.system", "rabbitmq");
                    span?.SetTag("messaging.destination.name", QueueName);
                    try
                    {
                        var copy = ea.Body.ToArray();
                        var evt = JsonSerializer.Deserialize<ReportChangedEvent>(copy);
                        if (evt is not null && evt.ReportId != Guid.Empty)
                        {
                            using var scope = scopes.CreateScope();
                            var index = scope.ServiceProvider.GetRequiredService<ElasticsearchReportIndex>();
                            await index.SyncReportAsync(evt.ReportId, stoppingToken);
                        }
                        await channel.BasicAckAsync(ea.DeliveryTag, false, stoppingToken);
                    }
                    catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                    {
                        // Container shutdown: unacknowledged deliveries are redelivered.
                    }
                    catch (Exception ex)
                    {
                        logger.LogWarning(ex, "RabbitMQ consumer failed; requeueing event.");
                        await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken);
                        await channel.BasicNackAsync(ea.DeliveryTag, false, true, stoppingToken);
                    }
                };
                await channel.BasicConsumeAsync(QueueName, autoAck: false,
                    consumer: consumer, cancellationToken: stoppingToken);
                await Task.Delay(Timeout.Infinite, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "RabbitMQ worker unavailable; retrying.");
                try { await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken); }
                catch (OperationCanceledException) { break; }
            }
        }
    }
}
