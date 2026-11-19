using KayipEsya.Api.Data;
using KayipEsya.Api.Models;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace KayipEsya.Tests;

public sealed class PickupConversationPersistenceModelTests
{
    private static AppDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite("Data Source=:memory:")
            .Options;
        return new AppDbContext(options);
    }

    [Fact]
    public void ConversationAndMessageTablesAreMapped()
    {
        using var db = CreateContext();
        var conversation = db.Model.FindEntityType(typeof(PickupConversation));
        var message = db.Model.FindEntityType(typeof(PickupConversationMessage));
        Assert.NotNull(conversation);
        Assert.NotNull(message);
        Assert.Equal("PickupConversations", conversation!.GetTableName());
        Assert.Equal("PickupConversationMessages", message!.GetTableName());
    }

    [Fact]
    public void ARequesterHasOnlyOneConversationPerLocation()
    {
        using var db = CreateContext();
        var entity = db.Model.FindEntityType(typeof(PickupConversation));
        Assert.NotNull(entity);
        var uniqueIndex = entity!.GetIndexes().SingleOrDefault(index =>
            index.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { "PickupLocationId", "RequesterId" }));
        Assert.NotNull(uniqueIndex);
        Assert.True(uniqueIndex!.IsUnique);
    }

    [Fact]
    public void MessageBodyHasDatabaseLengthLimit()
    {
        using var db = CreateContext();
        var entity = db.Model.FindEntityType(typeof(PickupConversationMessage));
        Assert.NotNull(entity);
        var body = entity!.FindProperty(nameof(PickupConversationMessage.Body));
        Assert.NotNull(body);
        Assert.False(body!.IsNullable);
        Assert.Equal(500, body.GetMaxLength());
    }

    [Fact]
    public void MessageReferencesConversationAndSenderWithoutCascadeDeletes()
    {
        using var db = CreateContext();
        var entity = db.Model.FindEntityType(typeof(PickupConversationMessage));
        Assert.NotNull(entity);
        foreach (var propertyName in new[] { "PickupConversationId", "SenderId" })
        {
            var foreignKey = entity!.GetForeignKeys().SingleOrDefault(fk =>
                fk.Properties.Count == 1 && fk.Properties[0].Name == propertyName);
            Assert.NotNull(foreignKey);
            Assert.Equal(DeleteBehavior.Restrict, foreignKey!.DeleteBehavior);
        }
    }

    [Fact]
    public void ConversationReferencesRequesterAndPickupPointWithoutCascadeDeletes()
    {
        using var db = CreateContext();
        var entity = db.Model.FindEntityType(typeof(PickupConversation));
        Assert.NotNull(entity);
        foreach (var propertyName in new[] { "PickupLocationId", "RequesterId" })
        {
            var foreignKey = entity!.GetForeignKeys().SingleOrDefault(fk =>
                fk.Properties.Count == 1 && fk.Properties[0].Name == propertyName);
            Assert.NotNull(foreignKey);
            Assert.Equal(DeleteBehavior.Restrict, foreignKey!.DeleteBehavior);
        }
    }
}
