using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace KayipEsya.Api.Services;

public sealed class AuthAbuseProtection(TimeProvider clock)
{
    public enum IpQuota { Login, Register }

    private const int FailureLimit = 5;
    private const int FailureCapacity = 8192;
    private const int IpCapacity = 8192;
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan CleanupInterval = TimeSpan.FromSeconds(10);
    private static readonly byte[] PartitionKey = RandomNumberGenerator.GetBytes(32);

    private readonly object gate = new();
    private readonly Dictionary<(string Network, string EmailDigest), FailureWindow> failures = new();
    private long lastCleanup = clock.GetTimestamp();

    private readonly IpWindows loginIps = new(clock, 30);
    private readonly IpWindows registerIps = new(clock, 12);

    public static Task ApplyIpQuotaAsync(HttpContext context, RequestDelegate next)
    {
        var quota = context.GetEndpoint()?.Metadata.GetMetadata<IpQuotaMarker>();
        if (quota is null) return next(context);

        var protection = context.RequestServices.GetRequiredService<AuthAbuseProtection>();
        var retryAfter = protection.CheckIpQuota(quota.Quota, context.Connection.RemoteIpAddress);
        if (retryAfter is null) return next(context);

        context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        SetRetryAfter(context, retryAfter.Value);
        return Task.CompletedTask;
    }

    public sealed record IpQuotaMarker(IpQuota Quota);

    public TimeSpan? CheckIpQuota(IpQuota quota, IPAddress? address) =>
        (quota == IpQuota.Login ? loginIps : registerIps).Check(NetworkKey(address));

    public TimeSpan? CheckOverflowQuota(IPAddress? address) =>
        loginIps.Check(NetworkKey(address), overflow: true);

    private sealed class IpWindows(TimeProvider clock, int limit)
    {
        private readonly object gate = new();
        private readonly Dictionary<string, IpWindow> windows = new();
        private readonly Queue<string> expirationOrder = new();

        public TimeSpan? Check(string network, bool overflow = false)
        {
            lock (gate)
            {
                long now = clock.GetTimestamp();
                while (expirationOrder.TryPeek(out var oldest) &&
                    clock.GetElapsedTime(windows[oldest].Start, now) >= Window)
                {
                    expirationOrder.Dequeue();
                    windows.Remove(oldest);
                }

                if (!windows.TryGetValue(network, out var state))
                {
                    // Do not evict a live quota or let a full table admit unmetered requests.
                    if (windows.Count == IpCapacity)
                        return Window - clock.GetElapsedTime(windows[expirationOrder.Peek()].Start, now);

                    state = new IpWindow(now);
                    windows.Add(network, state);
                    expirationOrder.Enqueue(network);
                }

                if (overflow)
                {
                    if (state.OverflowCount >= FailureLimit)
                        return Window - clock.GetElapsedTime(state.Start, now);

                    state.OverflowCount++;
                    return null;
                }

                if (state.Count >= limit)
                    return Window - clock.GetElapsedTime(state.Start, now);

                state.Count++;
                return null;
            }
        }
    }

    private sealed class IpWindow(long start)
    {
        public long Start { get; } = start;
        public int Count { get; set; }
        public int OverflowCount { get; set; }
    }

    // Only the connection address is trusted. IPv4-mapped addresses share their
    // IPv4 quota and IPv6 privacy addresses within a /64 share one quota.
    public static string NetworkKey(IPAddress? address)
    {
        if (address is null) return "unknown";
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        var bytes = address.GetAddressBytes();
        return Convert.ToHexString(bytes.AsSpan(0, bytes.Length == 16 ? 8 : 4));
    }

    public static void SetRetryAfter(HttpContext context, TimeSpan delay)
    {
        context.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(delay.TotalSeconds))
            .ToString(CultureInfo.InvariantCulture);
    }

    public LoginAttempt? TryBegin(IPAddress? address, string normalizedEmail,
        out TimeSpan retryAfter, out bool capacityReached)
    {
        var key = (NetworkKey(address), Convert.ToHexString(
            HMACSHA256.HashData(PartitionKey, Encoding.UTF8.GetBytes(normalizedEmail))));
        lock (gate)
        {
            capacityReached = false;
            long now = clock.GetTimestamp();
            if (clock.GetElapsedTime(lastCleanup, now) >= CleanupInterval)
            {
                foreach (var entry in failures)
                {
                    if (clock.GetElapsedTime(entry.Value.Start, now) >= Window)
                        failures.Remove(entry.Key);
                }
                lastCleanup = now;
            }

            if (failures.TryGetValue(key, out var state) &&
                clock.GetElapsedTime(state.Start, now) >= Window)
            {
                failures.Remove(key);
                state = null;
            }

            if (state is null)
            {
                if (failures.Count >= FailureCapacity)
                {
                    capacityReached = true;
                    retryAfter = Window;
                    return null;
                }
                state = new FailureWindow(now);
                failures.Add(key, state);
            }

            if (state.Failures + state.InFlight >= FailureLimit)
            {
                retryAfter = Window - clock.GetElapsedTime(state.Start, now);
                return null;
            }

            state.InFlight++;
            retryAfter = TimeSpan.Zero;
            return new LoginAttempt(this, key, state);
        }
    }

    internal sealed class FailureWindow(long start)
    {
        public long Start { get; } = start;
        public int Failures { get; set; }
        public int InFlight { get; set; }
    }

    public sealed class LoginAttempt : IDisposable
    {
        private readonly AuthAbuseProtection owner;
        private readonly (string Network, string EmailDigest) key;
        private readonly FailureWindow state;
        private bool failed;
        private bool succeeded;
        private bool disposed;

        internal LoginAttempt(AuthAbuseProtection owner,
            (string Network, string EmailDigest) key, FailureWindow state)
        {
            this.owner = owner;
            this.key = key;
            this.state = state;
        }

        public void Fail() => failed = true;
        public void Succeed() => succeeded = true;

        public void Dispose()
        {
            lock (owner.gate)
            {
                if (disposed) return;
                disposed = true;
                if (!owner.failures.TryGetValue(key, out var current) || current != state) return;

                state.InFlight--;
                if (succeeded) state.Failures = 0;
                if (failed) state.Failures++;
                if (state.InFlight == 0 && state.Failures == 0) owner.failures.Remove(key);
            }
        }
    }
}
