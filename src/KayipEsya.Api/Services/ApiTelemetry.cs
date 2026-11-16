using System.Diagnostics;
using System.Diagnostics.Metrics;
using OpenTelemetry;
using OpenTelemetry.Exporter;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace KayipEsya.Api.Services;

/// <summary>
/// Opt-in OpenTelemetry tracing and metrics. Never add user identifiers,
/// tokens, report text, locations, photo URLs or message content as tags.
/// </summary>
public static class ApiTelemetry
{
    public const string ServiceName = "kayip-esya-api";
    public const string InstrumentName = "KayipEsya.Api";
    public static readonly ActivitySource Activities = new(InstrumentName);
    private static readonly Meter Meter = new(InstrumentName);
    public static readonly Counter<long> ReportsCreated =
        Meter.CreateCounter<long>("kayipesya.reports.created", description: "New item reports");
    public static readonly Counter<long> ReportsResolved =
        Meter.CreateCounter<long>("kayipesya.reports.resolved", description: "Resolved item reports");

    public static void AddApiTelemetry(this WebApplicationBuilder builder)
    {
        if (!builder.Configuration.GetValue<bool>("Observability:Enabled"))
            return;

        var endpoint = builder.Configuration["Observability:OtlpEndpoint"]
            ?? "http://127.0.0.1:14318";
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var collectorUri) ||
            collectorUri.Scheme != Uri.UriSchemeHttp)
            throw new InvalidOperationException(
                "Observability:OtlpEndpoint must be an absolute local HTTP URL.");

        builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(ServiceName))
            .WithTracing(traces => traces
                .AddSource(InstrumentName)
                .AddSource("Npgsql")
                .AddAspNetCoreInstrumentation(options =>
                {
                    options.Filter = context =>
                        !context.Request.Path.StartsWithSegments("/health");
                })
                .AddHttpClientInstrumentation()
                .AddOtlpExporter(options =>
                {
                    options.Endpoint = new Uri(collectorUri.ToString().TrimEnd('/') + "/v1/traces");
                    options.Protocol = OtlpExportProtocol.HttpProtobuf;
                }))
            .WithMetrics(metrics => metrics
                .AddMeter(InstrumentName)
                .AddMeter("Npgsql")
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddOtlpExporter(options =>
                {
                    options.Endpoint = new Uri(collectorUri.ToString().TrimEnd('/') + "/v1/metrics");
                    options.Protocol = OtlpExportProtocol.HttpProtobuf;
                }));
    }
}
