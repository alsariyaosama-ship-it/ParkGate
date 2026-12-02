using System.Reflection;
using System.Windows.Forms;
using ParkGate.Application.Beneficiaries.DTOs;
using ParkGate.Application.Beneficiaries.Services;
using ParkGate.Application.Common;
using ParkGate.Application.Security;
using ParkGate.Domain.EntryCards;
using ParkGate.Domain.Enums;
using ParkGate.WinForms.Controls;
using ParkGate.WinForms.Forms;
using ParkGate.WinForms.Resources;
using NSubstitute;
using Shouldly;

namespace ParkGate.ArchitectureTests;

/// <summary>T11.4 (ADR-034): the workstation type decides the screen.</summary>
public sealed class WorkstationScreenTests
{
    [Theory]
    [InlineData(WorkstationType.EntryDesk, UserRole.Operator, MainForm.StartScreen.CheckInDesk)]
    [InlineData(WorkstationType.EntryDesk, UserRole.Admin, MainForm.StartScreen.CheckInDesk)]
    [InlineData(WorkstationType.GamesDesk, UserRole.Operator, MainForm.StartScreen.GiftRedemption)]
    [InlineData(WorkstationType.GamesDesk, UserRole.Supervisor, MainForm.StartScreen.GiftRedemption)]
    [InlineData(WorkstationType.Office, UserRole.Admin, MainForm.StartScreen.Welcome)]
    [InlineData(WorkstationType.Office, UserRole.Operator, MainForm.StartScreen.Welcome)]
    public void MainForm_StartScreen_FollowsTheWorkstationType(WorkstationType type, UserRole role, MainForm.StartScreen expected)
    {
        var (user, workstation) = Session(role, type);
        using var form = TestUi.Create<MainForm>(user, workstation);

        form.ChooseStartScreen().ShouldBe(expected);
    }

    [Theory]
    [InlineData(UserRole.Operator)]
    [InlineData(UserRole.Admin)]
    public void MainForm_OnAGamesDesk_ShowsOnlyTheFileMenu(UserRole role)
    {
        var (user, workstation) = Session(role, WorkstationType.GamesDesk);
        using var form = TestUi.Create<MainForm>(user, workstation);

        form.ApplyPermissions();

        GetField<ToolStripMenuItem>(form, "_menuFile").Available.ShouldBeTrue();
        GetField<ToolStripMenuItem>(form, "_menuChangePassword").Available.ShouldBeTrue();
        GetField<ToolStripMenuItem>(form, "_menuLogout").Available.ShouldBeTrue();
        GetField<ToolStripMenuItem>(form, "_menuOperations").Available.ShouldBeFalse();
        GetField<ToolStripMenuItem>(form, "_menuManagement").Available.ShouldBeFalse();
        GetField<ToolStripMenuItem>(form, "_menuReports").Available.ShouldBeFalse();
        GetField<ToolStripMenuItem>(form, "_menuHelp").Available.ShouldBeFalse();
    }

    [Fact]
    public void MainForm_AdminOnAnEntryDesk_SeesNoManagementOrReports()
    {
        var (user, workstation) = Session(UserRole.Admin, WorkstationType.EntryDesk);
        using var form = TestUi.Create<MainForm>(user, workstation);

        form.ApplyPermissions();

        GetField<ToolStripMenuItem>(form, "_menuOperations").Available.ShouldBeTrue();
        GetField<ToolStripMenuItem>(form, "_menuCheckIn").Available.ShouldBeTrue();
        GetField<ToolStripMenuItem>(form, "_menuGiftRedemption").Available.ShouldBeFalse();
        GetField<ToolStripMenuItem>(form, "_menuManagement").Available.ShouldBeFalse();
        GetField<ToolStripMenuItem>(form, "_menuReports").Available.ShouldBeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CheckInDesk_GiftQrScanned_SaysGiftsAreRedeemedAtTheGamesDesk(bool arabicDigits)
    {
        var beneficiaries = Substitute.For<IBeneficiaryService>();
        var (user, _) = Session(UserRole.Operator, WorkstationType.EntryDesk);
        using var control = TestUi.Create<CheckInDeskControl>(beneficiaries, user);
        var giftQr = ShortCardToken.Encode(Guid.NewGuid(), QrPurpose.GiftVoucher);
        GetField<TextBox>(control, "_txtCardNumber").Text = arabicDigits ? ToArabicIndic(giftQr) : giftQr;

        await control.LookupCardAsync();

        var banner = GetField<StatusBanner>(control, "_statusBanner");
        banner.State.ShouldBe(BannerState.Warning);
        banner.Title.ShouldBe(Strings.Banner_GiftRedeemAtGamesDeskOnly);
        await beneficiaries.DidNotReceiveWithAnyArgs().LookupByCardNumberAsync(default!, default, default);
    }

    // ── T11.7: the office locks after 5 idle minutes, whatever Security.AutoLockMinutes says ──

    [Theory]
    [InlineData(WorkstationType.Office, 0, 5)]
    [InlineData(WorkstationType.Office, 30, 5)]
    [InlineData(WorkstationType.Office, 2, 5)]
    [InlineData(WorkstationType.EntryDesk, 30, 30)]
    [InlineData(WorkstationType.EntryDesk, 0, 0)]
    [InlineData(WorkstationType.GamesDesk, 15, 15)]
    public void IdleLockMinutes_OfficeIsFixedAtFive_DesksFollowTheSetting(WorkstationType type, int setting, int expected)
    {
        MainForm.IdleLockMinutes(type, setting).ShouldBe(expected);
    }

    private static (CurrentUserContext User, CurrentWorkstationContext Workstation) Session(UserRole role, WorkstationType type)
    {
        var workstation = new CurrentWorkstationContext("PC-01");
        workstation.SetWorkstation(1, "PC-01", "PC 1", type);
        var user = new CurrentUserContext(workstation);
        user.SetUser(5, "user5", "User Five", role);
        return (user, workstation);
    }

    private static string ToArabicIndic(string digits) =>
        string.Concat(digits.Select(c => (char)('٠' + (c - '0'))));

    private static T GetField<T>(object owner, string name) =>
        (T)owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!;
}
