using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using KayipEsya.Api.Data;
using KayipEsya.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace KayipEsya.Api.Services;

/// <summary>
/// Secondary, eventually-consistent search index. PostgreSQL/SQLite remains the
/// authority for current status and authorization. No contact details are indexed.
/// </summary>
public sealed class ElasticsearchReportIndex(
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration,
    IServiceScopeFactory scopes,
    ILogger<ElasticsearchReportIndex> logger)
{
    private string IndexName => IntegrationNames.IndexName(configuration);
    public bool Enabled => configuration.GetValue<bool>("Elasticsearch:Enabled");

    private HttpClient Client()
    {
        var client = httpClientFactory.CreateClient(nameof(ElasticsearchReportIndex));
        client.BaseAddress = new Uri(
            configuration["Elasticsearch:Url"] ?? "http://127.0.0.1:9201");
        client.Timeout = TimeSpan.FromSeconds(5);
        return client;
    }

    public async Task EnsureIndexAsync(CancellationToken ct)
    {
        if (!Enabled) return;
        using var client = Client();
        using var response = await client.PutAsJsonAsync("/" + IndexName, new
        {
            mappings = new
            {
                properties = new
                {
                    title = new { type = "text", analyzer = "standard" },
                    category = new { type = "keyword" },
                    color = new { type = "keyword" },
                    brand = new { type = "keyword" },
                    location = new { type = "text" },
                    reportType = new { type = "keyword" }
                }
            }
        }, ct);
        if (response.IsSuccessStatusCode) return;
        var body = await response.Content.ReadAsStringAsync(ct);
        if (response.StatusCode == HttpStatusCode.BadRequest &&
            body.Contains("resource_already_exists_exception", StringComparison.Ordinal)) return;
        throw new InvalidOperationException(
            $"Elasticsearch index creation failed: {(int)response.StatusCode}");
    }

    public async Task SyncReportAsync(Guid reportId, CancellationToken ct)
    {
        if (!Enabled) return;
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var report = await db.Reports.AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == reportId, ct);
        using var client = Client();
        var url = $"/{IndexName}/_doc/{reportId:N}?refresh=false";
        if (report is null || report.Status != ReportStatus.Active || report.IsHidden)
        {
            using var deletion = await client.DeleteAsync(url, ct);
            if (!deletion.IsSuccessStatusCode && deletion.StatusCode != HttpStatusCode.NotFound)
                throw new InvalidOperationException("Elasticsearch delete failed.");
            return;
        }

        // Exclude email, account IDs, sensitive description and ownership proofs.
        using var result = await client.PutAsJsonAsync(url, new
        {
            title = report.Title,
            category = report.Category,
            color = report.Color,
            brand = report.Brand,
            location = report.LocationText,
            reportType = report.ReportType.ToString()
        }, ct);
        result.EnsureSuccessStatusCode();
    }

    public async Task ReindexExistingAsync(CancellationToken ct)
    {
        if (!Enabled) return;
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        // Bounded prototype; implement paginated reindex before larger pilot.
        var ids = await db.Reports.AsNoTracking().OrderBy(x => x.Id)
            .Select(x => x.Id).Take(1000).ToListAsync(ct);
        foreach (var id in ids) await SyncReportAsync(id, ct);
        logger.LogInformation("Elasticsearch resynchronized {Count} reports.", ids.Count);
    }

    public async Task<IReadOnlyList<Guid>?> SearchIdsAsync(
        string query, int limit, CancellationToken ct)
    {
        if (!Enabled) return null;
        using var client = Client();
        var json = JsonSerializer.Serialize(new
        {
            size = Math.Min(limit * 4, 100),
            query = new
            {
                multi_match = new
                {
                    query,
                    fields = new[] { "title^3", "location" }
                }
            }
        });
        using var message = new HttpRequestMessage(
            HttpMethod.Post, $"/{IndexName}/_search")
        { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        using var result = await client.SendAsync(message, ct);
        result.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await result.Content.ReadAsStringAsync(ct));
        var ids = new List<Guid>();
        foreach (var hit in doc.RootElement.GetProperty("hits").GetProperty("hits").EnumerateArray())
        {
            if (Guid.TryParse(hit.GetProperty("_id").GetString(), out var id))
                ids.Add(id);
        }
        return ids;
    }
}
