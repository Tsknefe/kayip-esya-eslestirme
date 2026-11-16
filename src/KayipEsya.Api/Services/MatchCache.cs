using System.Text.Json;
using Microsoft.Extensions.Caching.Distributed;

namespace KayipEsya.Api.Services;

/// <summary>
/// Caches match previews for a short time. An outage never prevents matching:
/// on cache errors all callers fall back to PostgreSQL/SQLite.
/// Cached values contain no owner identities or contact information.
/// </summary>
public sealed class MatchCache(
    IDistributedCache cache,
    ILogger<MatchCache> logger,
    IConfiguration configuration)
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(20);
    private readonly bool _enabled = configuration.GetValue<bool>("Redis:Enabled");
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public async Task<T?> TryGetAsync<T>(string key, CancellationToken ct)
        where T : class
    {
        if (!_enabled) return null;
        try
        {
            var bytes = await cache.GetAsync(key, ct);
            return bytes is null ? null : JsonSerializer.Deserialize<T>(bytes, Options);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Match cache unavailable (read); using database.");
            return null;
        }
    }

    public async Task TrySetAsync<T>(string key, T value, CancellationToken ct)
    {
        if (!_enabled) return;
        try
        {
            await cache.SetAsync(key, JsonSerializer.SerializeToUtf8Bytes(value, Options),
                new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = Lifetime }, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Match cache unavailable (write); ignoring.");
        }
    }
}
