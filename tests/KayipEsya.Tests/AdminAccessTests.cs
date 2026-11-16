using System.Security.Claims;
using KayipEsya.Api.Services;
using KayipEsya.Api.Models;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace KayipEsya.Tests;

public sealed class AdminAccessTests
{
    private static IConfiguration Config(params (string Key, string Value)[] entries)
    {
        var data = entries.ToDictionary(e => e.Key, e => (string?)e.Value);
        return new ConfigurationBuilder().AddInMemoryCollection(data).Build();
    }

    private static ClaimsPrincipal Principal(Guid userId, bool authenticated = true)
    {
        var identity = new ClaimsIdentity(
            new[] { new Claim("sub", userId.ToString()) },
            authenticated ? "Bearer" : null);
        return new ClaimsPrincipal(identity);
    }

    [Fact]
    public void NoAllowlistMeansNoAdminAccount()
    {
        var id = Guid.NewGuid();
        Assert.False(AdminAccess.IsConfiguredAdmin(id, Config()));
        Assert.False(AdminAccess.IsConfiguredAdmin(Principal(id), Config()));
    }

    [Fact]
    public void IndexedAllowlistGrantsOnlyExplicitUserId()
    {
        var admin = Guid.NewGuid();
        var stranger = Guid.NewGuid();
        var config = Config(("Admin:UserIds:0", admin.ToString()));

        Assert.True(AdminAccess.IsConfiguredAdmin(Principal(admin), config));
        Assert.False(AdminAccess.IsConfiguredAdmin(Principal(stranger), config));
    }

    [Fact]
    public void UnauthenticatedPrincipalCannotGainConfiguredPrivileges()
    {
        var id = Guid.NewGuid();
        var config = Config(("Admin:UserIds:0", id.ToString()));
        Assert.False(AdminAccess.IsConfiguredAdmin(Principal(id, authenticated: false), config));
    }

    [Fact]
    public void MalformedAndWildcardValuesNeverGrantAccess()
    {
        var id = Guid.NewGuid();
        var config = Config(("Admin:UserIds", "*;not-a-guid;admin"));
        Assert.False(AdminAccess.IsConfiguredAdmin(Principal(id), config));
        Assert.False(AdminAccess.IsConfiguredAdmin(Guid.Empty, config));
    }

    [Fact]
    public void SemicolonSeparatedAllowlistSupportsMultipleExplicitAdmins()
    {
        var admin1 = Guid.NewGuid();
        var admin2 = Guid.NewGuid();
        var other = Guid.NewGuid();
        var config = Config(("Admin:UserIds", admin1 + ";" + admin2));

        Assert.True(AdminAccess.IsConfiguredAdmin(Principal(admin1), config));
        Assert.True(AdminAccess.IsConfiguredAdmin(Principal(admin2), config));
        Assert.False(AdminAccess.IsConfiguredAdmin(Principal(other), config));
    }
    [Fact]
    public void StoredStaffCanReadDashboardButNotModeration()
    {
        var id = Guid.NewGuid();
        var config = Config();
        Assert.True(AdminAccess.HasMinimumRole(id, UserRole.Staff, config, UserRole.Staff));
        Assert.False(AdminAccess.HasMinimumRole(id, UserRole.Staff, config, UserRole.Moderator));
        Assert.False(AdminAccess.HasMinimumRole(id, UserRole.Staff, config, UserRole.Administrator));
    }

    [Fact]
    public void StoredModeratorAndAdministratorGetCorrespondingReadAccess()
    {
        var id = Guid.NewGuid();
        var config = Config();
        Assert.True(AdminAccess.HasMinimumRole(id, UserRole.Moderator, config, UserRole.Moderator));
        Assert.False(AdminAccess.HasMinimumRole(id, UserRole.Moderator, config, UserRole.Administrator));
        Assert.True(AdminAccess.HasMinimumRole(id, UserRole.Administrator, config, UserRole.Administrator));
    }

    [Fact]
    public void BootstrapAdminOverridesOrdinaryStoredRoleOnlyForExplicitGuid()
    {
        var root = Guid.NewGuid();
        var config = Config(("Admin:UserIds:0", root.ToString()));
        Assert.True(AdminAccess.HasMinimumRole(root, UserRole.User, config, UserRole.Administrator));
        Assert.False(AdminAccess.HasMinimumRole(Guid.NewGuid(), UserRole.User, config, UserRole.Staff));
    }

    [Fact]
    public void UndefinedPersistedRoleMustNeverGrantAccess()
    {
        var root = Guid.NewGuid();
        var config = Config(("Admin:UserIds:0", root.ToString()));
        Assert.False(AdminAccess.HasMinimumRole(root, (UserRole)999, config, UserRole.Staff));
    }

    [Fact]
    public void OrdinaryUserHasNoAdminPanelCapabilities()
    {
        var flags = AdminAccess.DescribeCapabilities(UserRole.User, bootstrap: false);
        Assert.False(flags.CanViewDashboard);
        Assert.False(flags.CanViewReports);
        Assert.False(flags.CanViewClaims);
        Assert.False(flags.CanViewUsers);
        Assert.False(flags.CanReviewModeration);
        Assert.False(flags.CanHideReports);
        Assert.False(flags.CanRestoreReports);
        Assert.False(flags.CanViewAudit);
        Assert.False(flags.CanManageRoles);
    }

    [Fact]
    public void StaffCapabilitiesAreStrictlyReadOnly()
    {
        var flags = AdminAccess.DescribeCapabilities(UserRole.Staff, bootstrap: false);
        Assert.True(flags.CanViewDashboard);
        Assert.True(flags.CanViewReports);
        Assert.True(flags.CanViewClaims);
        Assert.False(flags.CanViewUsers);
        Assert.False(flags.CanReviewModeration);
        Assert.False(flags.CanManageRoles);
    }

    [Fact]
    public void ModeratorCanReviewButCannotRestoreOrDelegateRoles()
    {
        var flags = AdminAccess.DescribeCapabilities(UserRole.Moderator, bootstrap: false);
        Assert.True(flags.CanReviewModeration);
        Assert.True(flags.CanHideReports);
        Assert.True(flags.CanViewUsers);
        Assert.False(flags.CanRestoreReports);
        Assert.False(flags.CanViewAudit);
        Assert.False(flags.CanManageRoles);
    }

    [Fact]
    public void DelegatedAdministratorCannotManageRoles()
    {
        var flags = AdminAccess.DescribeCapabilities(UserRole.Administrator, bootstrap: false);
        Assert.True(flags.CanRestoreReports);
        Assert.True(flags.CanViewAudit);
        Assert.False(flags.CanManageRoles);
    }

    [Fact]
    public void ExplicitBootstrapAdminCanManageRolesEvenWithOrdinaryStoredRole()
    {
        var flags = AdminAccess.DescribeCapabilities(UserRole.User, bootstrap: true);
        Assert.True(flags.CanViewDashboard);
        Assert.True(flags.CanRestoreReports);
        Assert.True(flags.CanManageRoles);
    }

}
