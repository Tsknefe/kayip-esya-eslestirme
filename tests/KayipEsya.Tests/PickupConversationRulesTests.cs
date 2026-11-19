using KayipEsya.Api.Models;
using KayipEsya.Api.Services;
using Xunit;

namespace KayipEsya.Tests;

public sealed class PickupConversationRulesTests
{
    private readonly Guid _requesterId = Guid.NewGuid();
    private readonly Guid _staffId = Guid.NewGuid();
    private readonly PickupLocation _location = new()
    {
        Id = Guid.NewGuid(),
        IsVerified = true,
        IsActive = true
    };

    private PickupConversation Conversation() => new()
    {
        PickupLocationId = _location.Id,
        RequesterId = _requesterId
    };

    private PickupLocationStaff Assignment() => new()
    {
        PickupLocationId = _location.Id,
        UserId = _staffId,
        IsActive = true
    };

    [Fact]
    public void OnlyApprovedActiveLocationsAcceptNewConversations()
    {
        Assert.True(PickupConversationRules.CanStart(_location, _requesterId));
        Assert.False(PickupConversationRules.CanStart(_location, Guid.Empty));
        Assert.False(PickupConversationRules.CanStart(null, _requesterId));
        _location.IsVerified = false;
        Assert.False(PickupConversationRules.CanStart(_location, _requesterId));
        _location.IsVerified = true;
        _location.IsActive = false;
        Assert.False(PickupConversationRules.CanStart(_location, _requesterId));
    }

    [Fact]
    public void RequesterReadsOwnHistoryAndStrangerCannot()
    {
        var chat = Conversation();
        Assert.True(PickupConversationRules.CanRead(chat, _location,
            _requesterId, null, null));
        Assert.False(PickupConversationRules.CanRead(chat, _location,
            Guid.NewGuid(), null, UserRole.Staff));
        _location.IsActive = false;
        chat.Status = PickupConversationStatus.Closed;
        Assert.True(PickupConversationRules.CanRead(chat, _location,
            _requesterId, null, null));
    }

    [Fact]
    public void StaffRequiresActiveAssignmentAndCurrentRole()
    {
        var chat = Conversation();
        var staff = Assignment();
        Assert.True(PickupConversationRules.CanRead(chat, _location,
            _staffId, staff, UserRole.Staff));
        Assert.False(PickupConversationRules.CanRead(chat, _location,
            _staffId, staff, UserRole.User));
        Assert.False(PickupConversationRules.CanRead(chat, _location,
            _staffId, null, UserRole.Staff));
        staff.IsActive = false;
        Assert.False(PickupConversationRules.CanRead(chat, _location,
            _staffId, staff, UserRole.Staff));
    }

    [Fact]
    public void WrongLocationAndWrongAssigneeNeverGrantAccess()
    {
        var chat = Conversation();
        var staff = Assignment();
        staff.PickupLocationId = Guid.NewGuid();
        Assert.False(PickupConversationRules.CanRead(chat, _location,
            _staffId, staff, UserRole.Staff));
        staff.PickupLocationId = _location.Id;
        staff.UserId = Guid.NewGuid();
        Assert.False(PickupConversationRules.CanRead(chat, _location,
            _staffId, staff, UserRole.Staff));
        Assert.False(PickupConversationRules.CanRead(chat,
            new PickupLocation { Id = Guid.NewGuid(), IsVerified = true, IsActive = true },
            _requesterId, null, null));
    }

    [Fact]
    public void RequesterAndAssignedStaffMaySendOnlyWhileOpen()
    {
        var chat = Conversation();
        var staff = Assignment();
        Assert.True(PickupConversationRules.CanSend(chat, _location,
            _requesterId, null, null));
        Assert.True(PickupConversationRules.CanSend(chat, _location,
            _staffId, staff, UserRole.Staff));
        Assert.False(PickupConversationRules.CanSend(chat, _location,
            Guid.NewGuid(), staff, UserRole.Staff));
        chat.Status = PickupConversationStatus.Closed;
        Assert.False(PickupConversationRules.CanSend(chat, _location,
            _requesterId, null, null));
        Assert.False(PickupConversationRules.CanSend(chat, _location,
            _staffId, staff, UserRole.Staff));
        Assert.True(PickupConversationRules.CanRead(chat, _location,
            _requesterId, null, null));
    }

    [Fact]
    public void PointDeactivationBlocksSendAndStaffRead()
    {
        var chat = Conversation();
        var staff = Assignment();
        _location.IsActive = false;
        Assert.False(PickupConversationRules.CanSend(chat, _location,
            _requesterId, null, null));
        Assert.False(PickupConversationRules.CanRead(chat, _location,
            _staffId, staff, UserRole.Staff));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("a")]
    [InlineData(" ab")]
    [InlineData("ab ")]
    [InlineData("a\nb")]
    [InlineData("a\tb")]
    public void InvalidMessageRejected(string? message)
    {
        Assert.False(PickupConversationRules.IsValidMessage(message));
    }

    [Fact]
    public void ValidMessageAcceptedWithinLimit()
    {
        Assert.True(PickupConversationRules.IsValidMessage("Merhaba"));
        Assert.True(PickupConversationRules.IsValidMessage(new string('a', 500)));
        Assert.False(PickupConversationRules.IsValidMessage(new string('a', 501)));
    }

    [Fact]
    public void InvalidConversationStateFailsClosed()
    {
        var chat = Conversation();
        chat.Status = (PickupConversationStatus)999;
        Assert.False(PickupConversationRules.CanRead(chat, _location,
            _requesterId, null, null));
    }
}
