using KayipEsya.Api.Data;
using KayipEsya.Api.Models;
using KayipEsya.Api.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace KayipEsya.Tests;

public sealed class UserNotificationServiceTests
{
    private static AppDbContext NewContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite("Data Source=:memory:")
            .Options;
        return new AppDbContext(options);
    }

    [Fact]
    public void NewClaimQueuesPrivateNotificationWithoutMessageText()
    {
        using var db = NewContext();
        var recipient = Guid.NewGuid();
        var actor = Guid.NewGuid();
        var claim = Guid.NewGuid();
        var eventKey = $"claim:{claim:N}:created";

        Assert.True(UserNotificationService.Queue(db,
            recipient, actor, UserNotificationKind.ClaimReceived,
            claim, eventKey));

        var item = Assert.Single(db.ChangeTracker.Entries<UserNotification>())
            .Entity;
        Assert.Equal(recipient, item.RecipientId);
        Assert.Equal(claim, item.ResourceId);
        Assert.Equal(UserNotificationKind.ClaimReceived, item.Kind);
        Assert.Equal(eventKey, item.EventKey);
        Assert.Null(item.ReadAtUtc);
        Assert.DoesNotContain("@", item.EventKey);
        Assert.DoesNotContain(" ", item.EventKey);
    }

    [Fact]
    public void DoesNotNotifyActorOrEmptyRecipient()
    {
        using var db = NewContext();
        var actor = Guid.NewGuid();
        var claim = Guid.NewGuid();

        Assert.False(UserNotificationService.Queue(db, actor, actor,
            UserNotificationKind.ClaimReviewed, claim,
            $"claim:{claim:N}:reviewed"));
        Assert.False(UserNotificationService.Queue(db, Guid.Empty, actor,
            UserNotificationKind.ClaimReviewed, claim,
            $"claim:{claim:N}:reviewed"));
        Assert.Empty(db.ChangeTracker.Entries<UserNotification>());
    }

    [Fact]
    public void RejectsRawPersonalTextInEventKeys()
    {
        using var db = NewContext();
        Assert.Throws<ArgumentException>(() =>
            UserNotificationService.Queue(db, Guid.NewGuid(), Guid.NewGuid(),
                UserNotificationKind.ClaimMessageReceived, Guid.NewGuid(),
                "user@example.com"));
        Assert.Throws<ArgumentException>(() =>
            UserNotificationService.Queue(db, Guid.NewGuid(), Guid.NewGuid(),
                UserNotificationKind.ClaimMessageReceived, Guid.NewGuid(),
                "private message body"));
        Assert.Empty(db.ChangeTracker.Entries<UserNotification>());
    }

    [Fact]
    public void NotificationHasRecipientAndDedupeIndexes()
    {
        using var db = NewContext();
        var entity = db.Model.FindEntityType(typeof(UserNotification));
        Assert.NotNull(entity);
        var indices = entity!.GetIndexes().ToList();

        Assert.Contains(indices, i => i.IsUnique &&
            i.Properties.Select(p => p.Name).SequenceEqual(
                new[] { nameof(UserNotification.RecipientId),
                    nameof(UserNotification.EventKey) }));
        Assert.Contains(indices, i =>
            i.Properties.Select(p => p.Name).SequenceEqual(
                new[] { nameof(UserNotification.RecipientId),
                    nameof(UserNotification.ReadAtUtc) }));
    }
}
