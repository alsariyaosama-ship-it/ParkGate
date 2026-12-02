using ParkGate.Application.Security;
using ParkGate.Domain.Enums;

namespace ParkGate.Application.Tests.Security;

/// <summary>ADR-034: the workstation type decides which permissions a session can use.</summary>
public sealed class WorkstationPolicyTests
{
    private static readonly Permission[] EntryDeskPermissions =
        [Permission.CheckIn, Permission.ViewTodayDeskEntries, Permission.IssueGift];

    private static readonly Permission[] GamesDeskPermissions = [Permission.RedeemGift];

    public static TheoryData<Permission> AllPermissions()
    {
        var data = new TheoryData<Permission>();
        foreach (var permission in Enum.GetValues<Permission>())
        {
            data.Add(permission);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(AllPermissions))]
    public void Allows_EntryDesk_OnlyCheckInTodayListAndGiftIssue(Permission permission)
    {
        WorkstationPolicy.Allows(WorkstationType.EntryDesk, permission)
            .ShouldBe(EntryDeskPermissions.Contains(permission));
    }

    [Theory]
    [MemberData(nameof(AllPermissions))]
    public void Allows_GamesDesk_OnlyGiftRedemption(Permission permission)
    {
        WorkstationPolicy.Allows(WorkstationType.GamesDesk, permission)
            .ShouldBe(GamesDeskPermissions.Contains(permission));
    }

    [Theory]
    [MemberData(nameof(AllPermissions))]
    public void Allows_Office_EverythingExceptDeskWork(Permission permission)
    {
        var deskWork = EntryDeskPermissions.Concat(GamesDeskPermissions);

        WorkstationPolicy.Allows(WorkstationType.Office, permission)
            .ShouldBe(!deskWork.Contains(permission));
    }

    [Theory]
    [MemberData(nameof(AllPermissions))]
    public void Allows_UnregisteredWorkstation_Nothing(Permission permission)
    {
        WorkstationPolicy.Allows(null, permission).ShouldBeFalse();
    }

    [Theory]
    [MemberData(nameof(AllPermissions))]
    public void Allows_Gate_NothingUntilF2(Permission permission)
    {
        WorkstationPolicy.Allows(WorkstationType.Gate, permission).ShouldBeFalse();
    }

    [Fact]
    public void Allows_EntryDesk_NeverRedeemsGifts()
    {
        WorkstationPolicy.Allows(WorkstationType.EntryDesk, Permission.RedeemGift).ShouldBeFalse();
    }

    [Theory]
    [InlineData(Permission.OverrideDenial)]
    [InlineData(Permission.VoidEntry)]
    [InlineData(Permission.OverrideGiftInterval)]
    [InlineData(Permission.VoidGift)]
    public void Allows_Desks_NeverGrantSupervisorActionsToTheSession(Permission permission)
    {
        WorkstationPolicy.Allows(WorkstationType.EntryDesk, permission).ShouldBeFalse();
        WorkstationPolicy.Allows(WorkstationType.GamesDesk, permission).ShouldBeFalse();
    }

    [Theory]
    [InlineData(UserRole.Operator, WorkstationType.EntryDesk, Permission.CheckIn, true)]
    [InlineData(UserRole.Operator, WorkstationType.EntryDesk, Permission.RedeemGift, false)]
    [InlineData(UserRole.Operator, WorkstationType.GamesDesk, Permission.RedeemGift, true)]
    [InlineData(UserRole.Operator, WorkstationType.GamesDesk, Permission.CheckIn, false)]
    [InlineData(UserRole.Operator, WorkstationType.Office, Permission.ViewReports, false)]
    [InlineData(UserRole.Admin, WorkstationType.EntryDesk, Permission.ManageUsers, false)]
    [InlineData(UserRole.Admin, WorkstationType.EntryDesk, Permission.RedeemGift, false)]
    [InlineData(UserRole.Admin, WorkstationType.EntryDesk, Permission.OverrideDenial, false)]
    [InlineData(UserRole.Admin, WorkstationType.EntryDesk, Permission.CheckIn, true)]
    [InlineData(UserRole.Admin, WorkstationType.Office, Permission.ManageUsers, true)]
    [InlineData(UserRole.Admin, WorkstationType.Office, Permission.CheckIn, false)]
    [InlineData(UserRole.Supervisor, WorkstationType.Office, Permission.ViewReports, true)]
    [InlineData(UserRole.Supervisor, WorkstationType.Office, Permission.ManageSettings, false)]
    [InlineData(UserRole.Supervisor, WorkstationType.GamesDesk, Permission.VoidGift, false)]
    public void CurrentUserContext_Has_RoleAndWorkstationMustBothAllow(
        UserRole role, WorkstationType type, Permission permission, bool expected)
    {
        var workstation = new CurrentWorkstationContext("PC-01");
        workstation.SetWorkstation(1, "PC-01", "PC 1", type);
        var user = new CurrentUserContext(workstation);
        user.SetUser(1, "user", "User", role);

        user.Has(permission).ShouldBe(expected);
        user.HasAny(permission).ShouldBe(expected);
    }

    [Fact]
    public void CurrentUserContext_Has_FollowsATypeChangeOfTheCurrentWorkstation()
    {
        var workstation = new CurrentWorkstationContext("PC-01");
        workstation.SetWorkstation(1, "PC-01", "PC 1", WorkstationType.EntryDesk);
        var user = new CurrentUserContext(workstation);
        user.SetUser(1, "admin", "Admin", UserRole.Admin);
        user.Has(Permission.ManageUsers).ShouldBeFalse();

        workstation.SetWorkstation(1, "PC-01", "PC 1", WorkstationType.Office);

        user.Has(Permission.ManageUsers).ShouldBeTrue();
    }

    [Fact]
    public void CurrentUserContext_Has_NothingOnAnUnregisteredWorkstation()
    {
        var user = new CurrentUserContext(new CurrentWorkstationContext("PC-01"));
        user.SetUser(1, "admin", "Admin", UserRole.Admin);

        foreach (var permission in Enum.GetValues<Permission>())
        {
            user.Has(permission).ShouldBeFalse();
        }
    }
}
