using System.Security.Cryptography;
using System.Text;
using KayipEsya.Api.Data;
using KayipEsya.Api.Models;
using KayipEsya.Api.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace KayipEsya.Tests;

public sealed class PrivacyConsentReadTests
{
    [Theory]
    [InlineData("Development", "true", true)]
    [InlineData("Development", null, false)]
    [InlineData("Development", "false", false)]
    [InlineData("Development", "invalid", false)]
    [InlineData("Production", "true", false)]
    [InlineData("Staging", "true", false)]
    public void DraftApiRequiresDevelopmentAndExplicitOptIn(string environment, string? flag, bool expected)
        => Assert.Equal(expected, PrivacyConsentDraftCatalogue.IsEnabled(environment, flag));

    [Fact]
    public void DocumentsAreSeparateDraftsWithReproducibleDigests()
    {
        var documents = PrivacyConsentDraftCatalogue.Documents;
        Assert.Equal(3, documents.Count);
        Assert.Equal(3, documents.Select(x => x.Purpose).Distinct().Count());
        Assert.Equal(3, documents.Select(x => x.Sha256).Distinct().Count());
        Assert.All(documents, doc =>
        {
            Assert.True(doc.IsDraft);
            Assert.Equal(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(doc.Text)))
                .ToLowerInvariant(), doc.Sha256);
            Assert.Contains("TASLAĞI", doc.Text);
        });
    }

    [Fact]
    public async Task ReadsAreScopedBoundedAndDoNotInferGrantOrWrite()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var conn = new SqliteConnection("Data Source=:memory:;Foreign Keys=True");
        await conn.OpenAsync(ct);
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(conn).Options);
        await db.Database.EnsureCreatedAsync(ct);
        var a = new AppUser { Email = "read-a@example.test", DisplayName = "Synthetic A", PasswordHash = "test-only" };
        var b = new AppUser { Email = "read-b@example.test", DisplayName = "Synthetic B", PasswordHash = "test-only" };
        db.Users.AddRange(a,b);
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
        Assert.All(await PrivacyConsentReadService.ReadStatesAsync(db,a.Id,ct),
            x => { Assert.Equal(0,x.Revision); Assert.Null(x.LastAction); });
        var doc = PrivacyConsentDraftCatalogue.Documents[0];
        var now = new DateTime(2026,12,6,12,0,0,DateTimeKind.Utc);
        PrivacyConsentEvent Row(Guid id,int rev) => PrivacyConsentEvent.Record(id,doc.Purpose,
            rev % 2 == 1 ? PrivacyConsentAction.Grant : PrivacyConsentAction.Withdraw,
            rev,doc.Version,doc.Sha256,now);
        db.PrivacyConsentEvents.AddRange(Enumerable.Range(1,52).Select(i => Row(a.Id,i)));
        db.PrivacyConsentEvents.Add(Row(b.Id,1));
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
        var states = await PrivacyConsentReadService.ReadStatesAsync(db,a.Id,ct);
        var state = Assert.Single(states.Where(x => x.Purpose == doc.Purpose));
        Assert.Equal(52,state.Revision);
        Assert.Equal(PrivacyConsentAction.Withdraw,state.LastAction);
        Assert.All(states.Where(x => x.Purpose != doc.Purpose),x => Assert.Equal(0,x.Revision));
        var page = await PrivacyConsentReadService.ReadHistoryAsync(db,a.Id,doc.Purpose,null,ct);
        Assert.Equal(50,page.Items.Count);
        Assert.Equal(52,page.Items[0].Revision);
        Assert.Equal(3,page.NextBeforeRevision);
        var rest = await PrivacyConsentReadService.ReadHistoryAsync(db,a.Id,doc.Purpose,page.NextBeforeRevision,ct);
        Assert.Equal(new[] {2,1},rest.Items.Select(x => x.Revision).ToArray());
        Assert.Null(rest.NextBeforeRevision);
        var other = await PrivacyConsentReadService.ReadHistoryAsync(db,b.Id,doc.Purpose,null,ct);
        Assert.Equal(1,Assert.Single(other.Items).Revision);
        Assert.Equal(53,await db.PrivacyConsentEvents.CountAsync(ct));
        Assert.Empty(db.ChangeTracker.Entries());
    }
}
