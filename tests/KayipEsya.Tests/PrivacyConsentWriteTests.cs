using KayipEsya.Api.Data;
using KayipEsya.Api.Models;
using KayipEsya.Api.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static KayipEsya.Api.Services.PrivacyConsentWriteService;

namespace KayipEsya.Tests;

public sealed class PrivacyConsentWriteTests
{
    [Theory]
    [InlineData("Development", "true", "true", true)]
    [InlineData("Development", "true", null, false)]
    [InlineData("Development", "false", "true", false)]
    [InlineData("Production", "true", "true", false)]
    [InlineData("Staging", "true", "true", false)]
    public void WritesRequireBothDevelopmentFlags(string environment, string? read, string? write, bool expected)
        => Assert.Equal(expected, PrivacyConsentDraftCatalogue.IsWriteEnabled(environment, read, write));

    [Fact]
    public async Task GrantWithdrawAndRegrantPreserveEvidenceAndPurposeIsolation()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var connection = new SqliteConnection("Data Source=:memory:;Foreign Keys=True");
        await connection.OpenAsync(ct);
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync(ct);
        var a = new AppUser { Email = "write-a@example.test", DisplayName = "Synthetic A", PasswordHash = "test-only" };
        var b = new AppUser { Email = "write-b@example.test", DisplayName = "Synthetic B", PasswordHash = "test-only" };
        db.Users.AddRange(a,b);
        await db.SaveChangesAsync(ct);
        var doc = PrivacyConsentDraftCatalogue.Documents[0];
        var previous = PrivacyConsentDraftCatalogue.ArchivedV1[0];
        var clock = TimeProvider.System;
        Task<Outcome> Write(PrivacyConsentAction action, int revision, string? version = null, string? hash = null)
            => RecordAsync(db, a.Id, doc.Purpose, action, revision, version, hash, clock, ct);

        Assert.Equal(ResultStatus.Conflict, (await Write(PrivacyConsentAction.Grant,0,previous.Version,previous.Sha256)).Status);
        Assert.Equal(ResultStatus.Conflict, (await Write(PrivacyConsentAction.Grant,0,doc.Version,new string('0',64))).Status);
        Assert.False((await Write(PrivacyConsentAction.Withdraw,0)).Changed);
        Assert.Empty(await db.PrivacyConsentEvents.ToListAsync(ct));

        var grant = await Write(PrivacyConsentAction.Grant,0,doc.Version,doc.Sha256);
        Assert.Equal(new Outcome(ResultStatus.Ok,true,1,PrivacyConsentAction.Grant),grant);
        Assert.Equal(ResultStatus.Conflict,(await Write(PrivacyConsentAction.Grant,0,doc.Version,doc.Sha256)).Status);
        Assert.False((await Write(PrivacyConsentAction.Grant,1,doc.Version,doc.Sha256)).Changed);
        Assert.Equal(ResultStatus.Conflict,(await Write(PrivacyConsentAction.Withdraw,0)).Status);
        Assert.Equal(new Outcome(ResultStatus.Ok,true,2,PrivacyConsentAction.Withdraw),
            await Write(PrivacyConsentAction.Withdraw,1));
        Assert.False((await Write(PrivacyConsentAction.Withdraw,2)).Changed);
        Assert.Equal(new Outcome(ResultStatus.Ok,true,3,PrivacyConsentAction.Grant),
            await Write(PrivacyConsentAction.Grant,2,doc.Version,doc.Sha256));
        var history = await db.PrivacyConsentEvents.AsNoTracking().OrderBy(x=>x.Revision).ToListAsync(ct);
        Assert.Equal(new[] {PrivacyConsentAction.Grant,PrivacyConsentAction.Withdraw,PrivacyConsentAction.Grant},
            history.Select(x=>x.Action).ToArray());
        Assert.All(history, row => { Assert.Equal(a.Id,row.UserId); Assert.Equal(doc.Purpose,row.Purpose);
            Assert.Equal(doc.Sha256,row.DocumentSha256); Assert.Equal(doc.Version,row.DocumentVersion); });
        Assert.All(await PrivacyConsentReadService.ReadStatesAsync(db,b.Id,ct),x=>Assert.Equal(0,x.Revision));
        Assert.All((await PrivacyConsentReadService.ReadStatesAsync(db,a.Id,ct)).Where(x=>x.Purpose!=doc.Purpose),
            x=>Assert.Equal(0,x.Revision));
    }

    [Fact]
    public async Task WithdrawalRetainsOriginalDocumentWhenCatalogueChanges()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var conn = new SqliteConnection("Data Source=:memory:;Foreign Keys=True");
        await conn.OpenAsync(ct);
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(conn).Options);
        await db.Database.EnsureCreatedAsync(ct);
        var user = new AppUser { Email = "old@example.test", DisplayName = "Synthetic", PasswordHash = "test-only" };
        db.Users.Add(user);
        var old = PrivacyConsentDraftCatalogue.ArchivedV1[0];
        db.PrivacyConsentEvents.Add(PrivacyConsentEvent.Record(user.Id,old.Purpose,PrivacyConsentAction.Grant,
            1,old.Version,old.Sha256,DateTime.UtcNow));
        await db.SaveChangesAsync(ct);
        var result = await RecordAsync(db,user.Id,old.Purpose,PrivacyConsentAction.Withdraw,1,null,null,TimeProvider.System,ct);
        Assert.True(result.Changed);
        var withdrawal = await db.PrivacyConsentEvents.AsNoTracking().SingleAsync(x=>x.Revision==2,ct);
        Assert.Equal(old.Version,withdrawal.DocumentVersion);
        Assert.Equal(old.Sha256,withdrawal.DocumentSha256);
    }
}
