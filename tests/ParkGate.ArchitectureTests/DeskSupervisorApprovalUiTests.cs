using System.Reflection;
using System.Windows.Forms;
using ParkGate.Application.Security;
using ParkGate.Domain.Enums;
using ParkGate.WinForms.Controls;
using ParkGate.WinForms.Forms;
using Shouldly;

namespace ParkGate.ArchitectureTests;

/// <summary>
/// T11.3 (ADR-034 rule 2): on a desk every supervisor action asks for the supervisor's name and password at that
/// moment, even when a supervisor is the one logged in.
/// </summary>
public sealed class DeskSupervisorApprovalUiTests
{
    [Theory]
    [InlineData(UserRole.Operator)]
    [InlineData(UserRole.Supervisor)]
    [InlineData(UserRole.Admin)]
    public void CheckInDesk_VoidOnAnEntryDesk_AlwaysAsksForASupervisor(UserRole role)
    {
        using var control = TestUi.Create<CheckInDeskControl>(Session(role, WorkstationType.EntryDesk));

        control.VoidNeedsSupervisorApproval.ShouldBeTrue();
    }

    [Theory]
    [InlineData(UserRole.Supervisor)]
    [InlineData(UserRole.Admin)]
    public void Beneficiaries_VoidAtTheOffice_BySupervisorOrAdmin_NeedsNoSecondSignIn(UserRole role)
    {
        using var control = TestUi.Create<BeneficiariesControl>(Session(role, WorkstationType.Office));

        control.VoidNeedsSupervisorApproval.ShouldBeFalse();
    }

    [Theory]
    [InlineData(UserRole.Supervisor)]
    [InlineData(UserRole.Admin)]
    public void Beneficiaries_VoidOnAnEntryDesk_AsksForASupervisor(UserRole role)
    {
        using var control = TestUi.Create<BeneficiariesControl>(Session(role, WorkstationType.EntryDesk));

        control.VoidNeedsSupervisorApproval.ShouldBeTrue();
    }

    [Theory]
    [InlineData(UserRole.Supervisor)]
    [InlineData(UserRole.Admin)]
    public void SupervisorAuthDialog_SupervisorLoggedIn_DoesNotPrefillTheirName(UserRole role)
    {
        using var dialog = TestUi.Create<SupervisorAuthDialog>(Session(role, WorkstationType.EntryDesk));

        dialog.SetContext(defaultReason: "reason");

        var userName = (TextBox)typeof(SupervisorAuthDialog)
            .GetField("_txtUsername", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(dialog)!;
        userName.Text.ShouldBeEmpty();
    }

    private static CurrentUserContext Session(UserRole role, WorkstationType type)
    {
        var workstation = new CurrentWorkstationContext("PC-01");
        workstation.SetWorkstation(1, "PC-01", "PC 1", type);
        var user = new CurrentUserContext(workstation);
        user.SetUser(5, "user5", "User Five", role);
        return user;
    }
}
