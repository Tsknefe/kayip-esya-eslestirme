using KayipEsya.Api.Data;
using KayipEsya.Api.Models;
using KayipEsya.Api.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace KayipEsya.Tests;

public sealed class StudentApplicationRetentionTests
{
    private static readonly DateTime Now = new(2026, 11, 29, 10, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(null, "30", "60")]
    [InlineData("false", "30", "60")]
    [InlineData("true", null, "60")]
    [InlineData("true", "0", "60")]
    [InlineData("true", "30", "3651")]
    [InlineData("true", "abc", "60")]
    public void MissingOrInvalidPolicyIsDisabled(string? enabled, string? pending, string? rejected)
    {
        var config = Config(enabled, pending, rejected);
        Assert.False(StudentApplicationRetention.TryReadPolicy(config, out var policy));
        Assert.Null(policy);
    }

    [Fact]
    public void ExplicitPolicyIsAccepted()
    {
        Assert.True(StudentApplicationRetention.TryReadPolicy(Config("true", "30", "60"), out var policy));
        Assert.Equal(new StudentApplicationRetention.Policy(30, 60), policy);
    }

    [Fact]
    public async Task PreviewCountsByStatusAndCorrectDateWithoutWriting()
    {
        // Explicit in-memory SQLite only. Never reads application connection strings.
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync(TestContext.Current.CancellationToken);
        var reviewer = new AppUser { DisplayName = "Synthetic reviewer", Email = "reviewer@example.test",
            PasswordHash = "synthetic-test-only", Role = UserRole.User };
        var approvedUser = new AppUser { DisplayName = "Synthetic approved", Email = "approved@example.test",
            StudentNumber = "1006", PasswordHash = "synthetic-test-only", Role = UserRole.User };
        db.Users.AddRange(reviewer, approvedUser);
        StudentApplication Row(int n, StudentApplicationStatus status, int created, int? reviewed = null) => new()
        {
            StudentNumber = (1000+n).ToString(), Email = $"student{n}@example.test", DisplayName = "Synthetic student",
            Status = status, CreatedAtUtc = Now.AddDays(-created),
            ReviewedAtUtc = reviewed.HasValue ? Now.AddDays(-reviewed.Value) : null,
            ReviewedByUserId = reviewed.HasValue ? reviewer.Id : null,
            DecisionReasonCode = status == StudentApplicationStatus.Rejected ? "invalid_application" : null,
            PasswordHash = status == StudentApplicationStatus.Pending ? "synthetic-test-only" : null,
            PrivacyNoticeVersion = "test", TermsVersion = "test", PrivacyNoticeSha256 = new string('a', 64),
            TermsSha256 = new string('b', 64), PrivacyAcknowledgedAtUtc = Now.AddDays(-created),
            TermsAcceptedAtUtc = Now.AddDays(-created)
        };
        var approved = Row(6, StudentApplicationStatus.Approved, 200, 100);
        approved.Id = approvedUser.Id;
        approved.ApprovedUserId = approvedUser.Id;
        approved.Email = approvedUser.Email;
        approved.DecisionReasonCode = "verified";
        db.StudentApplications.AddRange(
            Row(1, StudentApplicationStatus.Pending, 31),
            Row(2, StudentApplicationStatus.Pending, 30),
            Row(3, StudentApplicationStatus.Pending, 29),
            Row(4, StudentApplicationStatus.Rejected, 100, 60),
            Row(5, StudentApplicationStatus.Rejected, 100, 59), approved);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        db.ChangeTracker.Clear();
        var before = await Snapshot(db);
        var report = await StudentApplicationRetention.PreviewAsync(db, new(30, 60), Now, TestContext.Current.CancellationToken);
        Assert.True(report.DryRun);
        Assert.Equal(2, report.PendingCandidates);
        Assert.Equal(1, report.RejectedCandidates);
        Assert.Equal(Now.AddDays(-30), report.PendingCutoffUtc);
        Assert.Equal(Now.AddDays(-60), report.RejectedCutoffUtc);
        Assert.Equal(before, await Snapshot(db));
        Assert.Empty(db.ChangeTracker.Entries());
        Assert.Equal(2, await db.Users.CountAsync(TestContext.Current.CancellationToken));
    }

    private static async Task<string[]> Snapshot(AppDbContext db) =>
        (await db.StudentApplications.AsNoTracking().OrderBy(x => x.Id).ToListAsync(TestContext.Current.CancellationToken))
        .Select(x => System.Text.Json.JsonSerializer.Serialize(x)).ToArray();

    private static IConfiguration Config(string? enabled, string? pending, string? rejected) =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
        {
            ["StudentApplications:Retention:EnablePreview"] = enabled,
            ["StudentApplications:Retention:PendingDays"] = pending,
            ["StudentApplications:Retention:RejectedDays"] = rejected
        }).Build();
}
