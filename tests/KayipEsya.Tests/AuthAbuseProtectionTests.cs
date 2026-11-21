using System.Net;
using KayipEsya.Api.Services;
using Xunit;

namespace KayipEsya.Tests;

public sealed class AuthAbuseProtectionTests
{
    private static readonly IPAddress Address = IPAddress.Parse("192.0.2.10");

    [Fact]
    public void FailedAttemptsBlockOnlyTheAccountAndNetworkPairUntilTheWindowExpires()
    {
        var clock = new TestClock();
        var protection = new AuthAbuseProtection(clock);
        const string email = "one@example.test";

        RecordFailures(protection, email, 5);
        clock.Advance(TimeSpan.FromSeconds(20));
        Assert.Null(protection.TryBegin(Address, email, out var retryAfter, out _));
        Assert.Equal(TimeSpan.FromSeconds(40), retryAfter);

        using var otherAccount = Begin(protection, "two@example.test");
        using var otherNetwork = protection.TryBegin(IPAddress.Parse("192.0.2.11"), email, out _, out _);
        Assert.NotNull(otherNetwork);

        clock.Advance(retryAfter);
        using var recovered = Begin(protection, email);
    }

    [Fact]
    public void SuccessfulLoginClearsPriorFailures()
    {
        var protection = new AuthAbuseProtection(new TestClock());
        const string email = "one@example.test";

        RecordFailures(protection, email, 4);
        using (var success = Begin(protection, email)) success.Succeed();

        RecordFailures(protection, email, 4);
        using var available = Begin(protection, email);
    }

    [Fact]
    public void ConcurrentReservationsAreBoundedAndAnAbandonedReservationIsReturned()
    {
        var protection = new AuthAbuseProtection(new TestClock());
        const string email = "one@example.test";
        var attempts = Enumerable.Range(0, 5).Select(_ => Begin(protection, email)).ToArray();
        try
        {
            Assert.Null(protection.TryBegin(Address, email, out _, out _));
            attempts[0].Dispose();
            using var available = Begin(protection, email);
        }
        finally
        {
            foreach (var attempt in attempts) attempt.Dispose();
        }
    }

    [Fact]
    public void UniqueAccountKeysHaveABoundedCapacityAndExpiredEntriesAreReclaimed()
    {
        var clock = new TestClock();
        var protection = new AuthAbuseProtection(clock);
        for (int i = 0; i < 8192; i++)
            RecordFailures(protection, $"synthetic{i}@example.test", 1);

        Assert.Null(protection.TryBegin(Address, "overflow@example.test", out var retryAfter, out bool full));
        Assert.True(full);
        Assert.Equal(TimeSpan.FromMinutes(1), retryAfter);
        using (Begin(protection, "synthetic0@example.test")) { }

        clock.Advance(retryAfter);
        using var available = Begin(protection, "overflow@example.test");
    }

    [Fact]
    public void LateCompletionDoesNotChargeTheNextWindow()
    {
        var clock = new TestClock();
        var protection = new AuthAbuseProtection(clock);
        const string email = "one@example.test";

        using var oldAttempt = Begin(protection, email);
        clock.Advance(TimeSpan.FromMinutes(1));
        RecordFailures(protection, email, 4);
        oldAttempt.Fail();
        oldAttempt.Dispose();

        using var available = Begin(protection, email);
    }

    [Fact]
    public void NetworkNormalizationHandlesMappedIPv4AndIPv6PrivacyAddresses()
    {
        static string Key(string address) => AuthAbuseProtection.NetworkKey(IPAddress.Parse(address));

        Assert.Equal(Key("192.0.2.10"), Key("::ffff:192.0.2.10"));
        Assert.Equal(Key("2001:db8:1:2::1"), Key("2001:db8:1:2:1234:5678:abcd:ef01"));
        Assert.NotEqual(Key("2001:db8:1:2::1"), Key("2001:db8:1:3::1"));
    }

    [Theory]
    [InlineData(AuthAbuseProtection.IpQuota.Login, 30)]
    [InlineData(AuthAbuseProtection.IpQuota.Register, 12)]
    public void ExactIpQuotasAreIndependentAndRecover(AuthAbuseProtection.IpQuota quota, int limit)
    {
        var clock = new TestClock();
        var protection = new AuthAbuseProtection(clock);
        var other = IPAddress.Parse("192.0.2.11");
        for (int i = 0; i < limit; i++)
            Assert.Null(protection.CheckIpQuota(quota, Address));

        clock.Advance(TimeSpan.FromSeconds(40));
        Assert.Equal(TimeSpan.FromSeconds(20), protection.CheckIpQuota(quota, Address));
        Assert.Null(protection.CheckIpQuota(quota, other));
        clock.Advance(TimeSpan.FromSeconds(20));
        Assert.Null(protection.CheckIpQuota(quota, Address));
    }

    [Fact]
    public void FullIpTableKeepsExistingWindowsAndReclaimsExpiredWindows()
    {
        var clock = new TestClock();
        var protection = new AuthAbuseProtection(clock);
        const AuthAbuseProtection.IpQuota quota = AuthAbuseProtection.IpQuota.Login;
        for (int i = 0; i < 30; i++) Assert.Null(protection.CheckIpQuota(quota, Address));
        for (int i = 0; i < 8191; i++)
            Assert.Null(protection.CheckIpQuota(quota, new IPAddress(new byte[] { 10, 0, (byte)(i >> 8), (byte)i })));

        var fresh = IPAddress.Parse("192.0.2.11");
        Assert.Equal(TimeSpan.FromMinutes(1), protection.CheckIpQuota(quota, fresh));
        Assert.Equal(TimeSpan.FromMinutes(1), protection.CheckIpQuota(quota, Address));
        Assert.Null(protection.CheckIpQuota(AuthAbuseProtection.IpQuota.Register, fresh));
        clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Null(protection.CheckIpQuota(quota, fresh));
    }

    [Fact]
    public void OverflowVerificationIsBoundedPerNetworkAndRecovers()
    {
        var clock = new TestClock();
        var protection = new AuthAbuseProtection(clock);
        for (int i = 0; i < 5; i++) Assert.Null(protection.CheckOverflowQuota(Address));
        Assert.Equal(TimeSpan.FromMinutes(1), protection.CheckOverflowQuota(Address));
        Assert.Null(protection.CheckOverflowQuota(IPAddress.Parse("192.0.2.11")));
        clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Null(protection.CheckOverflowQuota(Address));
    }

    [Fact]
    public void ParallelCallsCannotExceedIpOrAccountPermits()
    {
        var protection = new AuthAbuseProtection(new TestClock());
        var attempts = new System.Collections.Concurrent.ConcurrentBag<AuthAbuseProtection.LoginAttempt>();
        int accepted = 0;
        Parallel.For(0, 64, index =>
        {
            if (protection.CheckIpQuota(AuthAbuseProtection.IpQuota.Login, Address) is null)
                Interlocked.Increment(ref accepted);
            var attempt = protection.TryBegin(Address, "parallel@example.test", out _, out _);
            if (attempt is not null) attempts.Add(attempt);
        });
        try
        {
            Assert.Equal(30, accepted);
            Assert.Equal(5, attempts.Count);
        }
        finally
        {
            foreach (var attempt in attempts) attempt.Dispose();
        }
    }

    private static AuthAbuseProtection.LoginAttempt Begin(AuthAbuseProtection protection, string email) =>
        Assert.IsType<AuthAbuseProtection.LoginAttempt>(protection.TryBegin(Address, email, out _, out _));

    private static void RecordFailures(AuthAbuseProtection protection, string email, int count)
    {
        for (int i = 0; i < count; i++)
        {
            using var attempt = Begin(protection, email);
            attempt.Fail();
        }
    }

    private sealed class TestClock : TimeProvider
    {
        private long timestamp;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => timestamp;
        public void Advance(TimeSpan duration) => timestamp += duration.Ticks;
    }
}
