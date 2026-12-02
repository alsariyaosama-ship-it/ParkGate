using System.Reflection;
using System.Windows.Forms;
using NSubstitute;
using ParkGate.Application.Auth.Services;
using ParkGate.Application.Common;
using ParkGate.Application.Users.DTOs;
using ParkGate.Application.Users.Services;
using ParkGate.Application.Workstations.DTOs;
using ParkGate.Application.Workstations.Services;
using ParkGate.Domain.Enums;
using ParkGate.WinForms.Common;
using ParkGate.WinForms.Forms;
using Shouldly;

namespace ParkGate.ArchitectureTests;

/// <summary>T11.7 (ADR-034 rule 4): sensitive office changes ask for the user's own password again.</summary>
public sealed class OfficeConfirmationUiTests
{
    [Fact]
    public async Task ConfirmPasswordDialog_RightPassword_KeepsTheToken()
    {
        var auth = Substitute.For<IAuthService>();
        auth.ConfirmCurrentUserAsync("secret", Arg.Any<CancellationToken>()).Returns(Result<string>.Success("tok-1"));
        using var dialog = TestUi.Create<ConfirmPasswordDialog>(auth);
        GetField<TextBox>(dialog, "_txtPassword").Text = "secret";

        await dialog.ConfirmAsync();

        dialog.DialogResult.ShouldBe(DialogResult.OK);
        dialog.ConfirmationToken.ShouldBe("tok-1");
    }

    [Fact]
    public async Task ConfirmPasswordDialog_WrongPassword_SaysSoAndStaysOpen()
    {
        var auth = Substitute.For<IAuthService>();
        auth.ConfirmCurrentUserAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Result<string>.Failure(Errors.Auth.InvalidCredentials));
        using var dialog = TestUi.Create<ConfirmPasswordDialog>(auth);
        GetField<TextBox>(dialog, "_txtPassword").Text = "wrong";

        await dialog.ConfirmAsync();

        dialog.DialogResult.ShouldNotBe(DialogResult.OK);
        dialog.ConfirmationToken.ShouldBeEmpty();
        GetField<Label>(dialog, "_lblError").Text.ShouldBe(ErrorMessages.GetMessage(Errors.Auth.InvalidCredentials));
        GetField<TextBox>(dialog, "_txtPassword").Text.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ResetUserPassword_SendsTheConfirmation_OrNothingWhenCancelled(bool confirms)
    {
        var users = Substitute.For<IUserService>();
        users.ResetPasswordAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(Result.Success());
        var confirmer = new FakePasswordConfirmer { Answer = confirms ? FakePasswordConfirmer.Token : null };
        using var dialog = TestUi.Create<ResetUserPasswordDialog>(users, confirmer);
        dialog.SetUser(new UserDto(7, "op", "Operator", UserRole.Operator, true, false, null));
        GetField<TextBox>(dialog, "_txtNewPassword").Text = "NewTempPass8";
        GetField<TextBox>(dialog, "_txtConfirmPassword").Text = "NewTempPass8";

        await dialog.SaveAsync();

        confirmer.Calls.ShouldBe(1);
        await users.Received(confirms ? 1 : 0).ResetPasswordAsync(7, "NewTempPass8", FakePasswordConfirmer.Token, Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(WorkstationType.EntryDesk, 0)]   // rename only
    [InlineData(WorkstationType.Office, 1)]      // type change
    public async Task EditWorkstation_AsksForThePasswordOnlyWhenTheTypeChanges(WorkstationType newType, int asks)
    {
        var ws = new WorkstationDto(2, "DESK-2", "Desk 2", WorkstationType.EntryDesk, true, DateTime.UtcNow);
        var service = Substitute.For<IWorkstationService>();
        service.UpdateAsync(Arg.Any<UpdateWorkstationRequest>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(Result<WorkstationDto>.Success(ws));
        var confirmer = new FakePasswordConfirmer();
        using var dialog = TestUi.Create<EditWorkstationDialog>(service, confirmer);
        dialog.SetWorkstation(ws);
        var combo = GetField<ComboBox>(dialog, "_cmbType");
        combo.SelectedIndex = combo.Items.Cast<object>().ToList()
            .FindIndex(i => (WorkstationType)i.GetType().GetProperty("Value")!.GetValue(i)! == newType);
        GetField<TextBox>(dialog, "_txtDisplayName").Text = "Desk Two";

        await dialog.SaveAsync();

        confirmer.Calls.ShouldBe(asks);
        await service.Received(1).UpdateAsync(
            Arg.Is<UpdateWorkstationRequest>(r => r.Type == newType), asks == 1 ? FakePasswordConfirmer.Token : null, Arg.Any<CancellationToken>());
    }

    private static T GetField<T>(object owner, string name) =>
        (T)owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!;
}
