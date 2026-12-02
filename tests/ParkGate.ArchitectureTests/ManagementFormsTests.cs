using System.Reflection;
using System.Windows.Forms;
using ParkGate.Application.AgeCategories.DTOs;
using ParkGate.Application.AgeCategories.Services;
using ParkGate.Application.Common;
using ParkGate.Application.Organizations.DTOs;
using ParkGate.Application.Organizations.Services;
using ParkGate.Application.Security;
using ParkGate.Application.Settings.Models;
using ParkGate.Application.Settings.Services;
using ParkGate.Application.Users.DTOs;
using ParkGate.Application.Users.Services;
using ParkGate.Application.Workstations.DTOs;
using ParkGate.Application.Workstations.Services;
using ParkGate.Domain.Enums;
using ParkGate.WinForms.Common;
using ParkGate.WinForms.Forms;
using ParkGate.WinForms.Resources;
using ParkGate.WinForms.Services;
using Shouldly;

namespace ParkGate.ArchitectureTests;

public sealed class ManagementFormsTests
{
    private static TControl GetField<TControl>(object target, string fieldName) where TControl : class
    {
        var field = target.GetType().GetField(fieldName, BindingFlags.NonPublic | BindingFlags.Instance);
        field.ShouldNotBeNull($"Field '{fieldName}' was not found on '{target.GetType().Name}'.");
        var val = field.GetValue(target) as TControl;
        val.ShouldNotBeNull($"Field '{fieldName}' could not be cast to '{typeof(TControl).Name}'.");
        return val;
    }

    #region Organizations Tests

    [Fact]
    public void EditOrganizationDialog_ParameterlessCtor_ShouldInitializeRtl()
    {
        using var dialog = TestUi.Create<EditOrganizationDialog>();
        dialog.RightToLeft.ShouldBe(RightToLeft.Yes);
        dialog.Text.ShouldBe(Strings.Title_AddOrganization);
    }

    [Fact]
    public async Task EditOrganizationDialog_CreateAndSave_ShouldCallCreateAsync()
    {
        var fakeService = new FakeOrganizationService();
        var fakeNotify = new FakeNotifyService();

        using var dialog = TestUi.Create<EditOrganizationDialog>(fakeService, fakeNotify);

        var txtCode = GetField<TextBox>(dialog, "_txtCode");
        var txtName = GetField<TextBox>(dialog, "_txtNameAr");
        var chkCustomCooldown = GetField<CheckBox>(dialog, "_chkCustomCooldown");
        var numCooldown = GetField<NumericUpDown>(dialog, "_numCooldownHours");

        txtCode.Text = "ORG1";
        txtName.Text = "جهة التجربة الأولى";
        chkCustomCooldown.Checked = true;
        numCooldown.Value = 24;

        await dialog.SaveAsync();

        dialog.DialogResult.ShouldBe(DialogResult.OK);
        dialog.SavedOrganization.ShouldNotBeNull();
        dialog.SavedOrganization!.Code.ShouldBe("ORG1");
        dialog.SavedOrganization.CooldownMinutes.ShouldBe(1440);
        fakeService.Created.Count.ShouldBe(1);
    }

    [Fact]
    public async Task OrganizationsForm_LoadAndToggleActive_ShouldWork()
    {
        var org = new OrganizationDto(1, "TADAMUN", "صندوق التضامن", 720, true, true);
        var fakeService = new FakeOrganizationService([org]);
        var fakeNotify = new FakeNotifyService { NextConfirmResult = true };

        using var form = TestUi.Create<OrganizationsForm>(fakeService, fakeNotify);
        await form.LoadOrganizationsAsync();

        var grid = GetField<DataGridView>(form, "_gridOrganizations");
        grid.Rows.Count.ShouldBe(1);
        grid.Rows[0].Cells[0].Value.ShouldBe("TADAMUN");

        await form.ToggleActiveAsync();

        fakeService.DeactivatedIds.ShouldContain(1);
    }

    [Fact]
    public async Task EditOrganizationDialog_CreateAndSave_ShouldCallCreateAsyncThenSetPolicyAsync()
    {
        var fakeService = new FakeOrganizationService();
        var fakeNotify = new FakeNotifyService();

        using var dialog = TestUi.Create<EditOrganizationDialog>(fakeService, fakeNotify);

        var txtCode = GetField<TextBox>(dialog, "_txtCode");
        var txtName = GetField<TextBox>(dialog, "_txtNameAr");
        var chkCustomCooldown = GetField<CheckBox>(dialog, "_chkCustomCooldown");
        var numCooldown = GetField<NumericUpDown>(dialog, "_numCooldownHours");
        var chkMaxCompanions = GetField<CheckBox>(dialog, "_chkMaxFreeCompanions");
        var numMaxCompanions = GetField<NumericUpDown>(dialog, "_numMaxFreeCompanions");
        var chkGiftEnabled = GetField<CheckBox>(dialog, "_chkGiftEnabled");
        var numGiftValue = GetField<NumericUpDown>(dialog, "_numGiftValue");
        var numGiftInterval = GetField<NumericUpDown>(dialog, "_numGiftIntervalDays");

        txtCode.Text = "ORG1";
        txtName.Text = "جهة التجربة الأولى";
        chkCustomCooldown.Checked = true;
        numCooldown.Value = 24;

        chkMaxCompanions.Checked = true;
        numMaxCompanions.Value = 4;

        chkGiftEnabled.Checked = true;
        numGiftValue.Value = 25.5m;
        numGiftInterval.Value = 60;

        await dialog.SaveAsync();

        dialog.DialogResult.ShouldBe(DialogResult.OK);
        dialog.SavedOrganization.ShouldNotBeNull();
        dialog.SavedOrganization!.Code.ShouldBe("ORG1");
        fakeService.Created.Count.ShouldBe(1);
        fakeService.PoliciesSet.Count.ShouldBe(1);
        fakeService.PoliciesSet[0].OrganizationId.ShouldBe(dialog.SavedOrganization.Id);
        fakeService.PoliciesSet[0].MaxFreeCompanions.ShouldBe(4);
        fakeService.PoliciesSet[0].GiftEnabled.ShouldBeTrue();
        fakeService.PoliciesSet[0].GiftValue.ShouldBe(25.5m);
        fakeService.PoliciesSet[0].GiftIntervalDays.ShouldBe(60);
    }

    [Fact]
    public async Task EditOrganizationDialog_EditAndSave_ShouldCallUpdateAsyncThenSetPolicyAsync()
    {
        var existing = new OrganizationDto(5, "OLD", "القديمة", 360, false, true, MaxFreeCompanions: 2, GiftEnabled: false, GiftValue: 0m, GiftIntervalDays: 30);
        var fakeService = new FakeOrganizationService([existing]);
        var fakeNotify = new FakeNotifyService();

        using var dialog = TestUi.Create<EditOrganizationDialog>(fakeService, fakeNotify);
        dialog.SetOrganization(existing);

        var txtName = GetField<TextBox>(dialog, "_txtNameAr");
        var chkMaxCompanions = GetField<CheckBox>(dialog, "_chkMaxFreeCompanions");
        var numMaxCompanions = GetField<NumericUpDown>(dialog, "_numMaxFreeCompanions");
        var chkGiftEnabled = GetField<CheckBox>(dialog, "_chkGiftEnabled");
        var numGiftValue = GetField<NumericUpDown>(dialog, "_numGiftValue");
        var numGiftInterval = GetField<NumericUpDown>(dialog, "_numGiftIntervalDays");

        txtName.Text = "الجهة المعدلة";
        chkMaxCompanions.Checked = true;
        numMaxCompanions.Value = 5;
        chkGiftEnabled.Checked = true;
        numGiftValue.Value = 15m;
        numGiftInterval.Value = 40;

        await dialog.SaveAsync();

        dialog.DialogResult.ShouldBe(DialogResult.OK);
        fakeService.Updated.Count.ShouldBe(1);
        fakeService.Updated[0].Id.ShouldBe(5);
        fakeService.Updated[0].NameAr.ShouldBe("الجهة المعدلة");

        fakeService.PoliciesSet.Count.ShouldBe(1);
        fakeService.PoliciesSet[0].OrganizationId.ShouldBe(5);
        fakeService.PoliciesSet[0].MaxFreeCompanions.ShouldBe(5);
        fakeService.PoliciesSet[0].GiftEnabled.ShouldBeTrue();
        fakeService.PoliciesSet[0].GiftValue.ShouldBe(15m);
        fakeService.PoliciesSet[0].GiftIntervalDays.ShouldBe(40);
    }

    // ── F8: entry days ──────────────────────────────────────────────────────

    [Fact]
    public async Task EditOrganizationDialog_EntryDays_LoadAndSaveTheChosenDays()
    {
        var existing = new OrganizationDto(5, "SSF", "صندوق التضامن", null, false, true, GiftEnabled: true, GiftValue: 10m,
            AllowedEntryDays: ParkGate.Domain.Enums.WeekDays.Saturday | ParkGate.Domain.Enums.WeekDays.Wednesday);
        var fakeService = new FakeOrganizationService([existing]);

        using var dialog = TestUi.Create<EditOrganizationDialog>(fakeService, new FakeNotifyService());
        dialog.SetOrganization(existing);

        GetField<CheckBox>(dialog, "_chkDaySaturday").Checked.ShouldBeTrue();
        GetField<CheckBox>(dialog, "_chkDaySunday").Checked.ShouldBeFalse();
        GetField<CheckBox>(dialog, "_chkDayWednesday").Checked.ShouldBeTrue();
        GetField<CheckBox>(dialog, "_chkGiftAnyDay").Checked.ShouldBeFalse();

        // Saturday and Wednesday become Sunday and Wednesday.
        GetField<CheckBox>(dialog, "_chkDaySaturday").Checked = false;
        GetField<CheckBox>(dialog, "_chkDaySunday").Checked = true;
        GetField<CheckBox>(dialog, "_chkGiftAnyDay").Checked = true;
        await dialog.SaveAsync();

        fakeService.PoliciesSet.Single().AllowedEntryDays.ShouldBe(ParkGate.Domain.Enums.WeekDays.Sunday | ParkGate.Domain.Enums.WeekDays.Wednesday);
        fakeService.PoliciesSet.Single().GiftAnyDay.ShouldBeTrue();
    }

    [Fact]
    public async Task EditOrganizationDialog_NoEntryDay_WarnsAndSavesNothing()
    {
        var existing = new OrganizationDto(5, "SSF", "صندوق التضامن", null, false, true);
        var fakeService = new FakeOrganizationService([existing]);
        var fakeNotify = new FakeNotifyService();

        using var dialog = TestUi.Create<EditOrganizationDialog>(fakeService, fakeNotify);
        dialog.SetOrganization(existing);
        foreach (var name in new[] { "Saturday", "Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday" })
        {
            GetField<CheckBox>(dialog, "_chkDay" + name).Checked = false;
        }

        await dialog.SaveAsync();

        fakeNotify.Warnings.ShouldContain(Strings.Val_EntryDaysRequired);
        fakeService.Updated.ShouldBeEmpty();
        fakeService.PoliciesSet.ShouldBeEmpty();
    }

    [Fact]
    public void EditOrganizationDialog_NewOrganization_HasEveryDayChecked()
    {
        using var dialog = TestUi.Create<EditOrganizationDialog>(new FakeOrganizationService([]), new FakeNotifyService());

        dialog.SelectedEntryDays.ShouldBe(ParkGate.Domain.Enums.WeekDays.All);
        GetField<CheckBox>(dialog, "_chkDaySaturday").Text.ShouldBe(WeekDaysText.Name(DayOfWeek.Saturday));
    }

    [Fact]
    public void WeekDaysText_Format_NamesTheDaysSaturdayFirst()
    {
        WeekDaysText.Format(ParkGate.Domain.Enums.WeekDays.Wednesday | ParkGate.Domain.Enums.WeekDays.Saturday)
            .ShouldBe(WeekDaysText.Name(DayOfWeek.Saturday) + Strings.Text_ListSeparator + WeekDaysText.Name(DayOfWeek.Wednesday));
        WeekDaysText.Name(DayOfWeek.Saturday).ShouldBe("السبت");
        WeekDaysText.Format(ParkGate.Domain.Enums.WeekDays.All).ShouldBe(Strings.Text_EveryDay);
    }

    [Fact]
    public void EditOrganizationDialog_GiftControls_ShouldBeDisabledWhenGiftsOff()
    {
        using var dialog = TestUi.Create<EditOrganizationDialog>();

        var chkGiftEnabled = GetField<CheckBox>(dialog, "_chkGiftEnabled");
        var numGiftValue = GetField<NumericUpDown>(dialog, "_numGiftValue");
        var numGiftInterval = GetField<NumericUpDown>(dialog, "_numGiftIntervalDays");

        chkGiftEnabled.Checked.ShouldBeFalse();
        numGiftValue.Enabled.ShouldBeFalse();
        numGiftInterval.Enabled.ShouldBeFalse();

        chkGiftEnabled.Checked = true;
        numGiftValue.Enabled.ShouldBeTrue();
        numGiftInterval.Enabled.ShouldBeTrue();

        chkGiftEnabled.Checked = false;
        numGiftValue.Enabled.ShouldBeFalse();
        numGiftInterval.Enabled.ShouldBeFalse();
    }

    [Fact]
    public async Task OrganizationsForm_PopulateGrid_ShouldDisplayGiftAndCompanionPolicyColumns()
    {
        var org = new OrganizationDto(1, "ORG_POLICY", "جهة السياسة", 720, false, true, MaxFreeCompanions: 3, GiftEnabled: true, GiftValue: 12.5m, GiftIntervalDays: 14);
        var fakeService = new FakeOrganizationService([org]);

        using var form = TestUi.Create<OrganizationsForm>(fakeService);
        await form.LoadOrganizationsAsync();

        var grid = GetField<DataGridView>(form, "_gridOrganizations");
        grid.Rows.Count.ShouldBe(1);
        var row = grid.Rows[0];
        row.Cells[3].Value.ShouldBe(Strings.Text_EveryDay);
        row.Cells[4].Value.ShouldBe("3");
        row.Cells[5].Value.ShouldBe("مفعلة");
        row.Cells[6].Value.ShouldNotBeNull();
        row.Cells[6].Value!.ToString()!.ShouldContain("12.5");
        row.Cells[7].Value.ShouldNotBeNull();
        row.Cells[7].Value!.ToString()!.ShouldContain("14");
    }

    #endregion

    #region AgeCategories Tests

    [Fact]
    public void EditAgeCategoryDialog_ParameterlessCtor_ShouldInitializeRtl()
    {
        using var dialog = TestUi.Create<EditAgeCategoryDialog>();
        dialog.RightToLeft.ShouldBe(RightToLeft.Yes);
        dialog.Text.ShouldBe(Strings.Title_AddAgeCategory);
    }

    [Fact]
    public async Task EditAgeCategoryDialog_CreateAndSave_ShouldCallCreateAsync()
    {
        var fakeService = new FakeAgeCategoryService();
        var fakeNotify = new FakeNotifyService();

        using var dialog = TestUi.Create<EditAgeCategoryDialog>(fakeService, fakeNotify);

        var txtName = GetField<TextBox>(dialog, "_txtNameAr");
        var txtDesc = GetField<TextBox>(dialog, "_txtDescriptionAr");
        var numSort = GetField<NumericUpDown>(dialog, "_numSortOrder");

        txtName.Text = "شاب";
        txtDesc.Text = "من 13 إلى 18 سنة";
        numSort.Value = 2;

        await dialog.SaveAsync();

        dialog.DialogResult.ShouldBe(DialogResult.OK);
        dialog.SavedCategory.ShouldNotBeNull();
        dialog.SavedCategory!.NameAr.ShouldBe("شاب");
        fakeService.Created.Count.ShouldBe(1);
    }

    [Fact]
    public async Task AgeCategoriesForm_LoadAndToggleActive_ShouldWork()
    {
        var cat = new AgeCategoryDto(1, "بالغ", "أكبر من 18 سنة", 1, true);
        var fakeService = new FakeAgeCategoryService([cat]);
        var fakeNotify = new FakeNotifyService { NextConfirmResult = true };

        using var form = TestUi.Create<AgeCategoriesForm>(fakeService, fakeNotify);
        await form.LoadAgeCategoriesAsync();

        var grid = GetField<DataGridView>(form, "_gridAgeCategories");
        grid.Rows.Count.ShouldBe(1);
        grid.Rows[0].Cells[0].Value.ShouldBe("بالغ");

        await form.ToggleActiveAsync();

        fakeService.DeactivatedIds.ShouldContain(1);
    }

    [Fact]
    public async Task EditAgeCategoryDialog_ExemptCheckbox_ShouldFlowIntoRequests()
    {
        var fakeService = new FakeAgeCategoryService();
        var fakeNotify = new FakeNotifyService();

        // 1. Create with exempt = true
        using (var createDialog = TestUi.Create<EditAgeCategoryDialog>(fakeService, fakeNotify))
        {
            var txtName = GetField<TextBox>(createDialog, "_txtNameAr");
            var chkExempt = GetField<CheckBox>(createDialog, "_chkIsCompanionLimitExempt");

            txtName.Text = "رضيع تجريبي";
            chkExempt.Checked = true;

            await createDialog.SaveAsync();
            createDialog.DialogResult.ShouldBe(DialogResult.OK);
            fakeService.Created.Count.ShouldBe(1);
            fakeService.Created[0].IsCompanionLimitExempt.ShouldBeTrue();
        }

        // 2. Edit with exempt = false
        var existing = new AgeCategoryDto(1, "طفل", "من 2 إلى 12", 2, true, IsCompanionLimitExempt: true);
        fakeService = new FakeAgeCategoryService([existing]);
        using (var editDialog = TestUi.Create<EditAgeCategoryDialog>(fakeService, fakeNotify))
        {
            editDialog.SetAgeCategory(existing);
            var chkExempt = GetField<CheckBox>(editDialog, "_chkIsCompanionLimitExempt");
            chkExempt.Checked.ShouldBeTrue();

            chkExempt.Checked = false;
            await editDialog.SaveAsync();
            editDialog.DialogResult.ShouldBe(DialogResult.OK);

            fakeService.Updated.Count.ShouldBe(1);
            fakeService.Updated[0].IsCompanionLimitExempt.ShouldBeFalse();
        }
    }

    [Fact]
    public async Task AgeCategoriesForm_PopulateGrid_ShouldDisplayExemptColumn()
    {
        var catExempt = new AgeCategoryDto(1, "رضيع", "أقل من سنتين", 1, true, IsCompanionLimitExempt: true);
        var catNonExempt = new AgeCategoryDto(2, "بالغ", "أكبر من 18 سنة", 2, true, IsCompanionLimitExempt: false);
        var fakeService = new FakeAgeCategoryService([catExempt, catNonExempt]);

        using var form = TestUi.Create<AgeCategoriesForm>(fakeService);
        await form.LoadAgeCategoriesAsync();

        var grid = GetField<DataGridView>(form, "_gridAgeCategories");
        grid.Rows.Count.ShouldBe(2);
        grid.Rows[0].Cells[3].Value.ShouldBe("نعم");
        grid.Rows[1].Cells[3].Value.ShouldBe("لا");
    }

    #endregion

    #region Workstations Tests

    [Fact]
    public void EditWorkstationDialog_ParameterlessCtor_ShouldInitializeRtl()
    {
        using var dialog = TestUi.Create<EditWorkstationDialog>();
        dialog.RightToLeft.ShouldBe(RightToLeft.Yes);
        dialog.Text.ShouldBe(Strings.Title_EditWorkstation);
    }

    [Fact]
    public void EditWorkstationDialog_TypeList_HasTheThreeWorkstationTypes()
    {
        // T11.5 (ADR-034): entry desk, games-ticket desk and office; the F2 gate is not offered.
        using var dialog = TestUi.Create<EditWorkstationDialog>();

        var types = GetField<ComboBox>(dialog, "_cmbType").Items.Cast<object>()
            .Select(i => ((WorkstationType)i.GetType().GetProperty("Value")!.GetValue(i)!, i.ToString()))
            .ToList();

        types.ShouldBe([
            (WorkstationType.EntryDesk, Strings.Ws_Type_Desk),
            (WorkstationType.GamesDesk, Strings.Ws_Type_GamesDesk),
            (WorkstationType.Office, Strings.Ws_Type_Office)]);
    }

    [Theory]
    [InlineData(WorkstationType.GamesDesk)]
    [InlineData(WorkstationType.Office)]
    public async Task WorkstationsForm_Grid_NamesTheNewTypesInArabic(WorkstationType type)
    {
        var ws = new WorkstationDto(1, "PC-1", "PC 1", type, true, DateTime.UtcNow);
        using var form = TestUi.Create<WorkstationsForm>(new FakeWorkstationService([ws]), new FakeNotifyService());

        await form.LoadWorkstationsAsync();

        var row = GetField<DataGridView>(form, "_gridWorkstations").Rows[0];
        row.Cells.Cast<DataGridViewCell>().Select(c => c.Value as string)
            .ShouldContain(type == WorkstationType.Office ? Strings.Ws_Type_Office : Strings.Ws_Type_GamesDesk);
    }

    [Fact]
    public async Task EditWorkstationDialog_UpdateAndSave_ShouldCallUpdateAsync()
    {
        var ws = new WorkstationDto(1, "DESK-1", "شباك 1", WorkstationType.EntryDesk, true, DateTime.UtcNow);
        var fakeService = new FakeWorkstationService([ws]);
        var fakeNotify = new FakeNotifyService();

        using var dialog = TestUi.Create<EditWorkstationDialog>(fakeService, fakeNotify);
        dialog.SetWorkstation(ws);

        var txtName = GetField<TextBox>(dialog, "_txtDisplayName");
        txtName.Text = "شباك المدخل الرئيسي";

        await dialog.SaveAsync();

        dialog.DialogResult.ShouldBe(DialogResult.OK);
        dialog.SavedWorkstation.ShouldNotBeNull();
        dialog.SavedWorkstation!.DisplayName.ShouldBe("شباك المدخل الرئيسي");
        fakeService.Updated.Count.ShouldBe(1);
    }

    [Fact]
    public async Task WorkstationsForm_LoadAndToggleActive_ShouldWork()
    {
        var ws = new WorkstationDto(1, "DESK-1", "شباك 1", WorkstationType.EntryDesk, true, DateTime.UtcNow);
        var fakeService = new FakeWorkstationService([ws]);
        var fakeNotify = new FakeNotifyService { NextConfirmResult = true };

        using var form = TestUi.Create<WorkstationsForm>(fakeService, fakeNotify);
        await form.LoadWorkstationsAsync();

        var grid = GetField<DataGridView>(form, "_gridWorkstations");
        grid.Rows.Count.ShouldBe(1);
        grid.Rows[0].Cells[0].Value.ShouldBe("DESK-1");

        await form.ToggleActiveAsync();

        fakeService.DeactivatedIds.ShouldContain(1);
    }

    #endregion

    #region Users Tests

    [Fact]
    public void CreateUserDialog_ParameterlessCtor_ShouldInitializeRtl()
    {
        using var dialog = TestUi.Create<CreateUserDialog>();
        dialog.RightToLeft.ShouldBe(RightToLeft.Yes);
        dialog.Text.ShouldBe(Strings.Title_CreateUser);
    }

    [Fact]
    public async Task CreateUserDialog_ValidationAndCreate_ShouldWork()
    {
        var fakeService = new FakeUserService();
        var fakeNotify = new FakeNotifyService();

        using var dialog = TestUi.Create<CreateUserDialog>(fakeService, fakeNotify);

        var txtUser = GetField<TextBox>(dialog, "_txtUserName");
        var txtFull = GetField<TextBox>(dialog, "_txtFullName");
        var txtPass = GetField<TextBox>(dialog, "_txtPassword");
        var txtConfirm = GetField<TextBox>(dialog, "_txtConfirmPassword");

        txtUser.Text = "op"; // short
        txtFull.Text = "Operator One";
        txtPass.Text = "pass123";
        txtConfirm.Text = "pass123";

        await dialog.SaveAsync();
        dialog.DialogResult.ShouldBe(DialogResult.None);
        fakeNotify.Warnings.Count.ShouldBeGreaterThan(0);

        txtUser.Text = "operator1";
        txtPass.Text = "password";
        txtConfirm.Text = "different";

        await dialog.SaveAsync();
        dialog.DialogResult.ShouldBe(DialogResult.None);

        txtConfirm.Text = "password";
        await dialog.SaveAsync();

        dialog.DialogResult.ShouldBe(DialogResult.OK);
        dialog.CreatedUser.ShouldNotBeNull();
        dialog.CreatedUser!.UserName.ShouldBe("operator1");
        fakeService.Created.Count.ShouldBe(1);
    }

    [Fact]
    public async Task ChangeUserRoleDialog_SetAndChangeRole_ShouldCallUpdateRoleAsync()
    {
        var user = new UserDto(1, "supervisor1", "Supervisor", UserRole.Supervisor, true, false, null);
        var fakeService = new FakeUserService([user]);
        var fakeNotify = new FakeNotifyService();

        using var dialog = TestUi.Create<ChangeUserRoleDialog>(fakeService, fakeNotify);
        dialog.SetUser(user);

        var cmbRole = GetField<ComboBox>(dialog, "_cmbRole");
        cmbRole.SelectedIndex = 2; // Admin

        await dialog.SaveAsync();

        dialog.DialogResult.ShouldBe(DialogResult.OK);
        dialog.UpdatedUser.ShouldNotBeNull();
        dialog.UpdatedUser!.Role.ShouldBe(UserRole.Admin);
    }

    [Fact]
    public async Task ResetUserPasswordDialog_ValidationAndReset_ShouldWork()
    {
        var user = new UserDto(1, "operator1", "Operator", UserRole.Operator, true, false, null);
        var fakeService = new FakeUserService([user]);
        var fakeNotify = new FakeNotifyService();

        using var dialog = TestUi.Create<ResetUserPasswordDialog>(fakeService, fakeNotify);
        dialog.SetUser(user);

        var txtPass = GetField<TextBox>(dialog, "_txtNewPassword");
        var txtConfirm = GetField<TextBox>(dialog, "_txtConfirmPassword");

        txtPass.Text = "123"; // short
        txtConfirm.Text = "123";
        await dialog.SaveAsync();
        dialog.DialogResult.ShouldBe(DialogResult.None);

        txtPass.Text = "NewTempPass123";
        txtConfirm.Text = "NewTempPass123";
        await dialog.SaveAsync();

        dialog.DialogResult.ShouldBe(DialogResult.OK);
        fakeService.ResetPasswords.ShouldContainKey(1);
    }

    [Fact]
    public async Task UsersForm_DeactivateSelf_ShouldBeBlocked()
    {
        var user = new UserDto(5, "admin", "Admin User", UserRole.Admin, true, false, null);
        var fakeService = new FakeUserService([user]);
        var fakeNotify = new FakeNotifyService();
        var currentUser = new FakeCurrentUser(5, "admin", "Admin User", UserRole.Admin);

        using var form = TestUi.Create<UsersForm>(fakeService, currentUser, fakeNotify);
        await form.LoadUsersAsync();

        await form.ToggleActiveAsync();

        fakeNotify.Warnings.ShouldContain(Strings.Msg_CannotDeactivateSelf);
        fakeService.DeactivatedIds.ShouldBeEmpty();
    }

    #endregion

    #region Settings Tests

    [Fact]
    public void SettingsForm_ParameterlessCtor_ShouldInitializeRtl()
    {
        using var form = TestUi.Create<SettingsForm>();
        form.RightToLeft.ShouldBe(RightToLeft.Yes);
        form.Text.ShouldBe(Strings.Title_Settings);
    }

    [Fact]
    public async Task SettingsForm_LoadAndSave_ShouldConvertHoursToMinutes()
    {
        var initialSettings = new AppSettingsModel(
            DefaultCooldownMinutes: 720,
            MaxGroupSize: 10,
            DenialDedupMinutes: 5,
            PrefillCompanionsFromLastVisit: true,
            DenialSoundEnabled: true,
            MaxFailedLogins: 5,
            LockoutMinutes: 15,
            AutoLockMinutes: 30,
            ParkName: "منتزه المرح",
            TimeZoneId: "Libya Standard Time");

        var fakeSettingsService = new FakeSettingsService(initialSettings);
        var fakeNotify = new FakeNotifyService();

        using var form = TestUi.Create<SettingsForm>(fakeSettingsService, fakeNotify);
        await form.LoadSettingsAsync();

        var numCooldown = GetField<NumericUpDown>(form, "_numCooldownHours");
        var txtParkName = GetField<TextBox>(form, "_txtParkName");

        numCooldown.Value.ShouldBe(12);
        txtParkName.Text.ShouldBe("منتزه المرح");

        // Change cooldown to 24 hours
        numCooldown.Value = 24;
        txtParkName.Text = "منتزه المرح العائلي الجديد";

        await form.SaveAsync();

        form.DialogResult.ShouldBe(DialogResult.OK);
        fakeSettingsService.Current.DefaultCooldownMinutes.ShouldBe(1440);
        fakeSettingsService.Current.ParkName.ShouldBe("منتزه المرح العائلي الجديد");
        fakeNotify.Infos.ShouldContain(Strings.Msg_SaveSettingsSuccess);
    }

    #endregion

    #region Fakes

    private sealed class FakeOrganizationService : IOrganizationService
    {
        private readonly List<OrganizationDto> _orgs;
        public List<CreateOrganizationRequest> Created { get; } = [];
        public List<UpdateOrganizationRequest> Updated { get; } = [];
        public List<SetOrganizationPolicyRequest> PoliciesSet { get; } = [];
        public List<int> DeactivatedIds { get; } = [];

        public FakeOrganizationService(IEnumerable<OrganizationDto>? orgs = null)
        {
            _orgs = orgs?.ToList() ?? [];
        }

        public Task<IReadOnlyList<OrganizationDto>> GetAllAsync(bool activeOnly = false, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<OrganizationDto>>(_orgs);

        public Task<Result<OrganizationDto>> GetByIdAsync(int id, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public Task<Result<OrganizationDto>> CreateAsync(CreateOrganizationRequest request, CancellationToken cancellationToken = default)
        {
            Created.Add(request);
            var created = new OrganizationDto(_orgs.Count + 1, request.Code, request.NameAr, request.CooldownMinutes, request.IsDefault, true);
            _orgs.Add(created);
            return Task.FromResult(Result<OrganizationDto>.Success(created));
        }

        public Task<Result<OrganizationDto>> UpdateAsync(UpdateOrganizationRequest request, CancellationToken cancellationToken = default)
        {
            Updated.Add(request);
            var match = _orgs.First(o => o.Id == request.Id);
            var updated = match with
            {
                Code = request.Code,
                NameAr = request.NameAr,
                CooldownMinutes = request.CooldownMinutes,
                IsDefault = request.IsDefault
            };
            return Task.FromResult(Result<OrganizationDto>.Success(updated));
        }

        public Task<Result> DeactivateAsync(int id, CancellationToken cancellationToken = default)
        {
            DeactivatedIds.Add(id);
            return Task.FromResult(Result.Success());
        }

        public Task<Result> ReactivateAsync(int id, CancellationToken cancellationToken = default)
            => Task.FromResult(Result.Success());

        public Task<Result<OrganizationDto>> SetPolicyAsync(SetOrganizationPolicyRequest request, CancellationToken cancellationToken = default)
        {
            PoliciesSet.Add(request);
            var match = _orgs.First(o => o.Id == request.OrganizationId);
            var updated = match with
            {
                MaxFreeCompanions = request.MaxFreeCompanions,
                GiftEnabled = request.GiftEnabled,
                GiftValue = request.GiftValue,
                GiftIntervalDays = request.GiftIntervalDays,
                AllowedEntryDays = request.AllowedEntryDays,
                GiftAnyDay = request.GiftAnyDay
            };
            return Task.FromResult(Result<OrganizationDto>.Success(updated));
        }
    }

    private sealed class FakeAgeCategoryService : IAgeCategoryService
    {
        private readonly List<AgeCategoryDto> _categories;
        public List<CreateAgeCategoryRequest> Created { get; } = [];
        public List<UpdateAgeCategoryRequest> Updated { get; } = [];
        public List<int> DeactivatedIds { get; } = [];

        public FakeAgeCategoryService(IEnumerable<AgeCategoryDto>? cats = null)
        {
            _categories = cats?.ToList() ?? [];
        }

        public Task<IReadOnlyList<AgeCategoryDto>> GetAllAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<AgeCategoryDto>>(_categories);

        public Task<IReadOnlyList<AgeCategoryDto>> GetActiveAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<AgeCategoryDto>>(_categories.Where(c => c.IsActive).ToList());

        public Task<Result<AgeCategoryDto>> GetByIdAsync(int id, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public Task<Result<AgeCategoryDto>> CreateAsync(CreateAgeCategoryRequest request, CancellationToken cancellationToken = default)
        {
            Created.Add(request);
            var created = new AgeCategoryDto(_categories.Count + 1, request.NameAr, request.DescriptionAr, request.SortOrder, true, request.IsCompanionLimitExempt);
            _categories.Add(created);
            return Task.FromResult(Result<AgeCategoryDto>.Success(created));
        }

        public Task<Result<AgeCategoryDto>> UpdateAsync(UpdateAgeCategoryRequest request, CancellationToken cancellationToken = default)
        {
            Updated.Add(request);
            var match = _categories.First(c => c.Id == request.Id);
            var updated = match with
            {
                NameAr = request.NameAr,
                DescriptionAr = request.DescriptionAr,
                SortOrder = request.SortOrder,
                IsCompanionLimitExempt = request.IsCompanionLimitExempt
            };
            return Task.FromResult(Result<AgeCategoryDto>.Success(updated));
        }

        public Task<Result> DeactivateAsync(int id, CancellationToken cancellationToken = default)
        {
            DeactivatedIds.Add(id);
            return Task.FromResult(Result.Success());
        }

        public Task<Result> ReactivateAsync(int id, CancellationToken cancellationToken = default)
            => Task.FromResult(Result.Success());
    }

    private sealed class FakeWorkstationService : IWorkstationService
    {
        private readonly List<WorkstationDto> _workstations;
        public List<UpdateWorkstationRequest> Updated { get; } = [];
        public List<int> DeactivatedIds { get; } = [];

        public FakeWorkstationService(IEnumerable<WorkstationDto>? ws = null)
        {
            _workstations = ws?.ToList() ?? [];
        }

        public Task<IReadOnlyList<WorkstationDto>> GetAllAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<WorkstationDto>>(_workstations);

        public Task<Result<WorkstationDto>> GetByIdAsync(int id, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public Task<Result<WorkstationDto>> UpdateAsync(UpdateWorkstationRequest request, string? confirmationToken = null, CancellationToken cancellationToken = default)
        {
            Updated.Add(request);
            var match = _workstations.First(w => w.Id == request.Id);
            var updated = match with
            {
                DisplayName = request.DisplayName,
                Type = request.Type
            };
            return Task.FromResult(Result<WorkstationDto>.Success(updated));
        }

        public Task<Result> DeactivateAsync(int id, CancellationToken cancellationToken = default)
        {
            DeactivatedIds.Add(id);
            return Task.FromResult(Result.Success());
        }

        public Task<Result> ReactivateAsync(int id, CancellationToken cancellationToken = default)
            => Task.FromResult(Result.Success());
    }

    private sealed class FakeUserService : IUserService
    {
        private readonly List<UserDto> _users;
        public List<CreateUserRequest> Created { get; } = [];
        public Dictionary<int, string> ResetPasswords { get; } = new();
        public List<int> DeactivatedIds { get; } = [];

        public FakeUserService(IEnumerable<UserDto>? users = null)
        {
            _users = users?.ToList() ?? [];
        }

        public Task<IReadOnlyList<UserDto>> GetAllAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<UserDto>>(_users);

        public Task<Result<UserDto>> GetByIdAsync(int id, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public Task<Result<UserDto>> CreateAsync(CreateUserRequest request, string? confirmationToken = null, CancellationToken cancellationToken = default)
        {
            Created.Add(request);
            var created = new UserDto(_users.Count + 1, request.UserName, request.FullName, request.Role, true, false, null);
            _users.Add(created);
            return Task.FromResult(Result<UserDto>.Success(created));
        }

        public Task<Result<UserDto>> UpdateRoleAsync(int id, UserRole newRole, string? confirmationToken = null, CancellationToken cancellationToken = default)
        {
            var match = _users.First(u => u.Id == id);
            var updated = match with { Role = newRole };
            return Task.FromResult(Result<UserDto>.Success(updated));
        }

        public Task<Result> ResetPasswordAsync(int id, string temporaryPassword, string? confirmationToken = null, CancellationToken cancellationToken = default)
        {
            ResetPasswords[id] = temporaryPassword;
            return Task.FromResult(Result.Success());
        }

        public Task<Result> DeactivateAsync(int id, string? confirmationToken = null, CancellationToken cancellationToken = default)
        {
            DeactivatedIds.Add(id);
            return Task.FromResult(Result.Success());
        }

        public Task<Result> ReactivateAsync(int id, string? confirmationToken = null, CancellationToken cancellationToken = default)
            => Task.FromResult(Result.Success());
    }

    private sealed class FakeSettingsService : ISettingsService
    {
        public AppSettingsModel Current { get; private set; }

        public FakeSettingsService(AppSettingsModel initial)
        {
            Current = initial;
        }

        public Task<AppSettingsModel> GetSettingsAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(Current);

        public Task<Result> UpdateSettingsAsync(UpdateSettingsRequest request, string? confirmationToken = null, CancellationToken cancellationToken = default)
        {
            Current = new AppSettingsModel(
                request.DefaultCooldownMinutes,
                request.MaxGroupSize,
                request.DenialDedupMinutes,
                request.PrefillCompanionsFromLastVisit,
                request.DenialSoundEnabled,
                request.MaxFailedLogins,
                request.LockoutMinutes,
                request.AutoLockMinutes,
                request.ParkName,
                request.TimeZoneId);

            return Task.FromResult(Result.Success());
        }

        public void InvalidateCache() { }
    }

    private sealed class FakeCurrentUser : ICurrentUser
    {
        public FakeCurrentUser(int userId, string userName, string fullName, UserRole role)
        {
            UserId = userId;
            UserName = userName;
            FullName = fullName;
            Role = role;
        }

        public int? UserId { get; }
        public string? UserName { get; }
        public string? FullName { get; }
        public UserRole? Role { get; }
        public bool IsAuthenticated => true;

        public bool Has(Permission permission) => RolePermissions.GetPermissions(Role ?? UserRole.Operator).Contains(permission);
        public bool HasAny(params Permission[] permissions) => permissions.Any(Has);
        public bool IsInRole(UserRole role) => Role == role;
    }

    private sealed class FakeNotifyService : INotifyService
    {
        public List<string> Infos { get; } = [];
        public List<string> Warnings { get; } = [];
        public List<string> Errors { get; } = [];
        public bool NextConfirmResult { get; set; } = true;

        public void Info(string message, string? title = null) => Infos.Add(message);
        public void Warning(string message, string? title = null) => Warnings.Add(message);
        public void Error(string message, string? title = null) => Errors.Add(message);
        public bool Confirm(string message, string? title = null) => NextConfirmResult;
    }

    #endregion
}
