using KayipEsya.Api.Models;
using KayipEsya.Api.Services;
using Xunit;

namespace KayipEsya.Tests;

public sealed class PickupConversationApiSecurityTests
{
    [Fact]
    public void UndefinedDatabaseRoleCannotGainStaffAccess()
    {
        var requesterId = Guid.NewGuid();
        var staffId = Guid.NewGuid();
        var location = new PickupLocation
        {
            Id = Guid.NewGuid(), IsVerified = true, IsActive = true
        };
        var conversation = new PickupConversation
        {
            PickupLocationId = location.Id, RequesterId = requesterId
        };
        var assignment = new PickupLocationStaff
        {
            PickupLocationId = location.Id, UserId = staffId,
            IsActive = true
        };
        Assert.False(PickupConversationRules.CanRead(
            conversation, location, staffId, assignment, (UserRole)999));
    }

    [Fact]
    public void SensitiveContactTextIsRejectedByPrivacyGuard()
    {
        Assert.True(SensitiveContentGuard.Analyze(null,
            "Eposta: test@example.com", null).RequiresReview);
        Assert.True(SensitiveContentGuard.Analyze(null,
            "Telefon: 0555 123 45 67", null).RequiresReview);
    }

    [Fact]
    public void ClosedConversationCannotSendButKeepsRequesterHistory()
    {
        var requesterId = Guid.NewGuid();
        var location = new PickupLocation
        {
            Id = Guid.NewGuid(), IsVerified = true, IsActive = true
        };
        var conversation = new PickupConversation
        {
            PickupLocationId = location.Id, RequesterId = requesterId,
            Status = PickupConversationStatus.Closed
        };
        Assert.True(PickupConversationRules.CanRead(conversation,
            location, requesterId, null, UserRole.User));
        Assert.False(PickupConversationRules.CanSend(conversation,
            location, requesterId, null, UserRole.User));
    }
}
