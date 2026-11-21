using System.Text.RegularExpressions;
using KayipEsya.Api.Services;
using Xunit;

namespace KayipEsya.Tests;

public sealed class HandoverTokenCodecTests
{
    [Fact]
    public void GeneratesOpaqueHighEntropyCanonicalToken()
    {
        var codes = Enumerable.Range(0, 100).Select(_ => HandoverTokenCodec.Generate()).ToArray();
        Assert.Equal(codes.Length, codes.Distinct(StringComparer.Ordinal).Count());
        foreach (var code in codes)
        {
            Assert.Matches(new Regex("^[A-Za-z0-9_-]{43}$"), code);
            Assert.True(HandoverTokenCodec.IsWellFormed(code));
            Assert.DoesNotContain("=", code);
        }
    }

    [Fact]
    public void HashAndVerifyNeverNeedToStorePlaintext()
    {
        var code = HandoverTokenCodec.Generate();
        var hash = HandoverTokenCodec.Hash(code);
        Assert.Equal(64, hash.Length);
        Assert.NotEqual(code, hash);
        Assert.True(HandoverTokenCodec.Verify(code, hash));
        Assert.False(HandoverTokenCodec.Verify(HandoverTokenCodec.Generate(), hash));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-code")]
    [InlineData("a@example.com")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAB")]
    public void RejectsMalformedOrNoncanonicalCodes(string code)
    {
        Assert.False(HandoverTokenCodec.IsWellFormed(code));
        Assert.False(HandoverTokenCodec.Verify(code, new string('0', 64)));
        Assert.Throws<ArgumentException>(() => HandoverTokenCodec.Hash(code));
    }

    [Fact]
    public void RejectsInvalidStoredHashesAndNoSecretInException()
    {
        var token = HandoverTokenCodec.Generate();
        Assert.False(HandoverTokenCodec.Verify(token, null));
        Assert.False(HandoverTokenCodec.Verify(token, "bad"));
        Assert.False(HandoverTokenCodec.Verify(token, new string('G', 64)));
        Assert.False(HandoverTokenCodec.Verify(null, new string('0', 64)));
        var ex = Assert.Throws<ArgumentException>(() => HandoverTokenCodec.Hash("invalid"));
        Assert.DoesNotContain(token, ex.ToString());
    }

    [Fact]
    public void TenMinuteTtlIsInclusiveAtStartExclusiveAtExpiry()
    {
        var start = new DateTimeOffset(2026, 11, 19, 12, 0, 0, TimeSpan.Zero);
        Assert.False(HandoverTokenCodec.IsValidNow(start, start.AddTicks(-1)));
        Assert.True(HandoverTokenCodec.IsValidNow(start, start));
        Assert.True(HandoverTokenCodec.IsValidNow(start, start.AddMinutes(10).AddTicks(-1)));
        Assert.False(HandoverTokenCodec.IsValidNow(start, start.AddMinutes(10)));
    }
}
