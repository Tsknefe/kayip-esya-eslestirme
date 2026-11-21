using KayipEsya.Api.Models;
using KayipEsya.Api.Services;
using Xunit;

namespace KayipEsya.Tests;

public sealed class ReportSearchFiltersTests
{
    private static ReportSearchFilters Parse(
        string? q = null, string? category = null, string? brand = null,
        string? color = null, string? location = null,
        string? type = null, string? from = null, string? to = null, int limit = 20)
    {
        Assert.True(ReportSearchFilters.TryCreate(q, category, brand, color,
            location, type, from, to, limit, out var filter, out var error), error);
        return filter;
    }

    [Fact]
    public void ExplicitFiltersWorkWithoutFreeTextAndDatesAreUtc()
    {
        var f = Parse(category: " Elektronik ", type: "found",
            from: "2026-11-01", to: "2026-11-21", limit: 30);
        Assert.Null(f.Query);
        Assert.Equal("Elektronik", f.Category);
        Assert.Equal(ReportType.Found, f.Kind);
        Assert.True(f.HasStructuredFilters);
        Assert.Equal(new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc), f.FromUtc);
        Assert.Equal(new DateTime(2026, 11, 22, 0, 0, 0, DateTimeKind.Utc), f.UntilExclusiveUtc);
        Assert.Equal(30, f.Limit);
    }

    [Theory]
    [InlineData(null, null, null, null, null, null, null, null, 20)]
    [InlineData("x", null, null, null, null, null, null, null, 20)]
    [InlineData("  ", null, null, null, null, null, null, null, 20)]
    [InlineData("test", null, null, null, null, "Delivered", null, null, 20)]
    [InlineData(null, null, null, null, null, "2", null, null, 20)]
    [InlineData(null, null, null, null, null, null, "2026-02-30", null, 20)]
    [InlineData(null, null, null, null, null, null, "2026-11-22", "2026-11-01", 20)]
    [InlineData(null, null, null, null, null, null, "01-11-2026", null, 20)]
    [InlineData(null, null, null, null, null, null, null, "2101-01-01", 20)]
    [InlineData("test", null, null, null, null, null, null, null, 0)]
    [InlineData("test", null, null, null, null, null, null, null, 51)]
    public void RejectsEmptyOrMalformedOrUnboundedQueries(
        string? q, string? category, string? brand, string? color,
        string? location, string? type, string? from, string? to, int limit)
    {
        Assert.False(ReportSearchFilters.TryCreate(q, category, brand, color,
            location, type, from, to, limit, out _, out var error));
        Assert.DoesNotContain("@example", error);
    }

    [Fact]
    public void DateToIsInclusiveWithoutGuessingLocalTime()
    {
        var f = Parse(from: "2026-11-21", to: "2026-11-21");
        var viewer = Guid.NewGuid();
        var reports = new[]
        {
            Create(Guid.NewGuid(), "One", new DateTime(2026, 11, 21, 23, 59, 59, DateTimeKind.Utc)),
            Create(Guid.NewGuid(), "Two", new DateTime(2026, 11, 22, 0, 0, 0, DateTimeKind.Utc))
        }.AsQueryable();
        Assert.Equal("One", Assert.Single(f.Apply(reports, viewer)).Title);
    }

    [Fact]
    public void AlwaysExcludesOwnHiddenAndNonActiveBeforeLimiting()
    {
        var viewer = Guid.NewGuid();
        var foreign = Guid.NewGuid();
        var rows = new[]
        {
            Create(viewer, "Visible Name", DateTime.UtcNow),
            Create(foreign, "Visible Name", DateTime.UtcNow, ReportStatus.Resolved),
            Create(foreign, "Visible Name", DateTime.UtcNow, hidden: true),
            Create(foreign, "Visible Name", DateTime.UtcNow, ReportStatus.Cancelled),
            Create(foreign, "Visible Name", DateTime.UtcNow)
        };
        var actual = Parse(q: "visible", limit: 1).Apply(rows.AsQueryable(), viewer).ToArray();
        Assert.Single(actual);
        Assert.Equal(rows[4].Id, actual[0].Id);
    }

    [Fact]
    public void CombinesTextCategoryBrandColorLocationKindAndDate()
    {
        var viewer = Guid.NewGuid();
        var eligible = Create(Guid.NewGuid(), "JBL Kulaklik", DateTime.UtcNow);
        var falseBrand = Create(Guid.NewGuid(), "JBL Kulaklik", DateTime.UtcNow);
        falseBrand.Brand = "Samsung";
        var falseType = Create(Guid.NewGuid(), "JBL Kulaklik", DateTime.UtcNow);
        falseType.ReportType = ReportType.Lost;
        var rows = new[] { eligible, falseBrand, falseType };
        var f = Parse(q: "JBL", category: "Elektro", brand: "jbL",
            color: "siYah", location: "kutuphane", type: "found",
            from: "2026-01-01", to: "2026-12-31");
        Assert.Equal(eligible.Id, Assert.Single(f.Apply(rows.AsQueryable(), viewer)).Id);
    }

    private static ItemReport Create(
        Guid owner, string title, DateTime happened,
        ReportStatus status = ReportStatus.Active, bool hidden = false) =>
        new()
        {
            OwnerId = owner, Title = title, ReportType = ReportType.Found,
            Status = status, IsHidden = hidden,
            Category = "Elektronik", Brand = "JBL", Color = "Siyah",
            LocationText = "Kampus Kutuphane", OccurredAtUtc = happened,
            CreatedAtUtc = happened
        };
}
