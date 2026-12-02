using NSubstitute;
using ParkGate.Application.AgeCategories.DTOs;
using ParkGate.Application.AgeCategories.Services;
using ParkGate.Application.AgeCategories.Validators;
using ParkGate.Application.Common;
using ParkGate.Application.Organizations.DTOs;
using ParkGate.Application.Organizations.Services;
using ParkGate.Application.Organizations.Validators;
using ParkGate.Application.Security;
using ParkGate.Application.Settings.Models;
using ParkGate.Application.Settings.Services;
using ParkGate.Application.Settings.Validators;
using ParkGate.Application.Tests.Common;
using ParkGate.Application.Users.DTOs;
using ParkGate.Application.Users.Services;
using ParkGate.Application.Users.Validators;
using ParkGate.Application.Workstations.DTOs;
using ParkGate.Application.Workstations.Services;
using ParkGate.Application.Workstations.Validators;
using ParkGate.Domain.Entities;
using ParkGate.Domain.Enums;

namespace ParkGate.Application.Tests.Management;

public sealed class ManagementServicesTests
{
    private readonly List<User> _users = [];
    private readonly List<Workstation> _workstations = [];
    private readonly List<Organization> _organizations = [];
    private readonly List<Beneficiary> _beneficiaries = [];
    private readonly List<EntryAttempt> _attempts = [];
    private readonly List<AgeCategory> _categories = [];
    private readonly FakeAppSettingRepository _settings = new();
    private readonly FakePasswordHasher _passwordHasher = new();
    private readonly CurrentUserContext _currentUser = TestSessions.OnOffice();
    private readonly CurrentWorkstationContext _currentWorkstation = new("ADMIN-PC");
    private readonly FakeUnitOfWorkFactory _uowFactory;

    public ManagementServicesTests()
    {
        var admin = new User("admin", "Administrator", "hash", UserRole.Admin);
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(admin, 1);
        _users.Add(admin);

        var org = new Organization("SOC", "صندوق التضامن", cooldownMinutes: 720, isDefault: true, isActive: true);
        typeof(Organization).GetProperty(nameof(Organization.Id))!.SetValue(org, 1);
        _organizations.Add(org);

        var ws = new Workstation("ADMIN-PC", "Admin PC", WorkstationType.Office);
        typeof(Workstation).GetProperty(nameof(Workstation.Id))!.SetValue(ws, 1);
        _workstations.Add(ws);
        var desk = new Workstation("DESK-02", "Desk 2", WorkstationType.EntryDesk);
        typeof(Workstation).GetProperty(nameof(Workstation.Id))!.SetValue(desk, 2);
        _workstations.Add(desk);

        _currentUser.SetUser(admin);
        _currentWorkstation.SetWorkstation(ws);

        _uowFactory = new FakeUnitOfWorkFactory(
            _users,
            _workstations,
            _settings,
            _organizations,
            _beneficiaries,
            _attempts,
            _categories);
    }

    [Fact]
    public async Task SettingsService_ShouldGetDefaults_AndAllowAdminUpdate()
    {
        var sut = new SettingsService(
            _settings,
            _uowFactory,
            _currentUser,
            _currentWorkstation,
            new UpdateSettingsRequestValidator(), TestSessions.Confirmations);

        var initial = await sut.GetSettingsAsync();
        initial.DefaultCooldownMinutes.ShouldBe(720);
        initial.MaxGroupSize.ShouldBe(10);
        initial.ParkName.ShouldBe("صندوق التضامن الاجتماعي — متنزه العائلة");
        initial.SuccessSoundEnabled.ShouldBeTrue(); // R5.7: default when the key was never saved
        initial.PrintEntryReceipt.ShouldBeTrue(); // T10.3: default when the key was never saved

        var updateReq = new UpdateSettingsRequest(
            DefaultCooldownMinutes: 480,
            MaxGroupSize: 15,
            DenialDedupMinutes: 10,
            PrefillCompanionsFromLastVisit: false,
            DenialSoundEnabled: true,
            MaxFailedLogins: 3,
            LockoutMinutes: 30,
            AutoLockMinutes: 5,
            ParkName: "New Park Name",
            TimeZoneId: "Libya Standard Time",
            SuccessSoundEnabled: false,
            PrintEntryReceipt: false);

        var result = await sut.UpdateSettingsAsync(updateReq, TestSessions.Confirm(_currentUser, _currentWorkstation));
        result.IsSuccess.ShouldBeTrue();

        var updated = await sut.GetSettingsAsync();
        updated.DefaultCooldownMinutes.ShouldBe(480);
        updated.MaxGroupSize.ShouldBe(15);
        updated.ParkName.ShouldBe("New Park Name");
        updated.SuccessSoundEnabled.ShouldBeFalse();
        updated.PrintEntryReceipt.ShouldBeFalse();
        updated.DenialSoundEnabled.ShouldBeTrue();

        _uowFactory.CurrentUow.AuditRowsAtLastSave.ShouldContain(w => w.Action == "SettingsUpdated");
    }

    [Fact]
    public async Task OrganizationService_ShouldPreventDeactivatingDefaultOrganization()
    {
        var sut = new OrganizationService(
            _uowFactory,
            _currentUser,
            _currentWorkstation,
            new CreateOrganizationRequestValidator(),
            new UpdateOrganizationRequestValidator(),
            new SetOrganizationPolicyRequestValidator());

        var result = await sut.DeactivateAsync(1);

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(Errors.Organization.CannotDeactivateDefault.Code);
    }

    [Fact]
    public async Task OrganizationService_CreateAndUpdate_ShouldWorkCorrectly()
    {
        var sut = new OrganizationService(
            _uowFactory,
            _currentUser,
            _currentWorkstation,
            new CreateOrganizationRequestValidator(),
            new UpdateOrganizationRequestValidator(),
            new SetOrganizationPolicyRequestValidator());

        var createResult = await sut.CreateAsync(new CreateOrganizationRequest("EDU", "وزارة التعليم", 360));
        createResult.IsSuccess.ShouldBeTrue();
        createResult.Value.Code.ShouldBe("EDU");

        var updateResult = await sut.UpdateAsync(new UpdateOrganizationRequest(createResult.Value.Id, "EDU", "وزارة التربية والتعليم", 480, false));
        updateResult.IsSuccess.ShouldBeTrue();
        updateResult.Value.NameAr.ShouldBe("وزارة التربية والتعليم");

        var deactResult = await sut.DeactivateAsync(createResult.Value.Id);
        deactResult.IsSuccess.ShouldBeTrue();

        var reactResult = await sut.ReactivateAsync(createResult.Value.Id);
        reactResult.IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task AgeCategoryService_ShouldCreateAndManageAgeCategories()
    {
        var sut = new AgeCategoryService(
            _uowFactory,
            _currentUser,
            _currentWorkstation,
            new CreateAgeCategoryRequestValidator(),
            new UpdateAgeCategoryRequestValidator());

        var createResult = await sut.CreateAsync(new CreateAgeCategoryRequest("رضيع", "أقل من سنتين", 1));
        createResult.IsSuccess.ShouldBeTrue();
        createResult.Value.NameAr.ShouldBe("رضيع");

        var all = await sut.GetAllAsync();
        all.Count.ShouldBe(1);

        var updateResult = await sut.UpdateAsync(new UpdateAgeCategoryRequest(createResult.Value.Id, "رضيع", "أقل من 3 سنوات", 1));
        updateResult.IsSuccess.ShouldBeTrue();
        updateResult.Value.DescriptionAr.ShouldBe("أقل من 3 سنوات");
    }

    [Fact]
    public async Task UserService_ShouldPreventDeactivatingSelf_AndSupportPasswordReset()
    {
        var sut = new UserService(
            _uowFactory,
            _passwordHasher,
            _currentUser,
            _currentWorkstation,
            new CreateUserRequestValidator(), TestSessions.Confirmations);

        // Admin cannot deactivate self
        var selfDeact = await sut.DeactivateAsync(1, TestSessions.Confirm(_currentUser, _currentWorkstation));
        selfDeact.IsFailure.ShouldBeTrue();
        selfDeact.Error.Code.ShouldBe(Errors.User.CannotDeactivateSelf.Code);

        // Admin creates a new operator
        var createResult = await sut.CreateAsync(new CreateUserRequest("op2", "Operator Two", "StrongPass1", UserRole.Operator), TestSessions.Confirm(_currentUser, _currentWorkstation));
        createResult.IsSuccess.ShouldBeTrue();
        createResult.Value.MustChangePassword.ShouldBeTrue();

        // Admin resets operator password
        var resetResult = await sut.ResetPasswordAsync(createResult.Value.Id, "NewTempPass8", TestSessions.Confirm(_currentUser, _currentWorkstation));
        resetResult.IsSuccess.ShouldBeTrue();

        // Admin changes operator role to supervisor
        var roleResult = await sut.UpdateRoleAsync(createResult.Value.Id, UserRole.Supervisor, TestSessions.Confirm(_currentUser, _currentWorkstation));
        roleResult.IsSuccess.ShouldBeTrue();
        roleResult.Value.Role.ShouldBe(UserRole.Supervisor);
    }

    [Fact]
    public async Task WorkstationService_ShouldUpdateAndToggleActiveStatus()
    {
        var sut = new WorkstationService(
            _uowFactory,
            _currentUser,
            _currentWorkstation,
            new UpdateWorkstationRequestValidator(), TestSessions.Confirmations);

        var updateResult = await sut.UpdateAsync(new UpdateWorkstationRequest(2, "Gate 1 Main", WorkstationType.Gate), TestSessions.Confirm(_currentUser, _currentWorkstation));
        updateResult.IsSuccess.ShouldBeTrue();
        updateResult.Value.DisplayName.ShouldBe("Gate 1 Main");
        updateResult.Value.Type.ShouldBe(WorkstationType.Gate);

        var deactResult = await sut.DeactivateAsync(2);
        deactResult.IsSuccess.ShouldBeTrue();

        var reactResult = await sut.ReactivateAsync(2);
        reactResult.IsSuccess.ShouldBeTrue();
    }

    // ── T11.5: workstation types change only from the office (ADR-034) ──

    [Fact]
    public async Task WorkstationService_TypeChange_AuditsOldAndNewType()
    {
        var sut = new WorkstationService(_uowFactory, _currentUser, _currentWorkstation, new UpdateWorkstationRequestValidator(), TestSessions.Confirmations);

        var result = await sut.UpdateAsync(new UpdateWorkstationRequest(2, "Games 1", WorkstationType.GamesDesk), TestSessions.Confirm(_currentUser, _currentWorkstation));

        result.IsSuccess.ShouldBeTrue();
        var details = _uowFactory.CurrentUow.AuditLogRows.Single(w => w.Action == "WorkstationUpdated").DetailsJson;
        using var json = System.Text.Json.JsonDocument.Parse(details!);
        json.RootElement.GetProperty("OldType").GetString().ShouldBe(nameof(WorkstationType.EntryDesk));
        json.RootElement.GetProperty("Type").GetString().ShouldBe(nameof(WorkstationType.GamesDesk));
    }

    [Theory]
    [InlineData(WorkstationType.EntryDesk)]
    [InlineData(WorkstationType.GamesDesk)]
    public async Task WorkstationService_FromAWorkstationThatIsNotAnOffice_IsForbidden(WorkstationType current)
    {
        // The service checks the workstation itself, not only the permission (defence in depth, T11.5).
        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.Has(Arg.Any<Permission>()).Returns(true);
        currentUser.UserId.Returns(1);
        var here = new CurrentWorkstationContext("DESK-02");
        here.SetWorkstation(2, "DESK-02", "Desk 2", current);
        var sut = new WorkstationService(_uowFactory, currentUser, here, new UpdateWorkstationRequestValidator(), TestSessions.Confirmations);

        var result = await sut.UpdateAsync(new UpdateWorkstationRequest(2, "Desk 2", WorkstationType.Office));

        result.Error.ShouldBe(Errors.General.Forbidden);
        _workstations.Single(w => w.Id == 2).Type.ShouldBe(WorkstationType.EntryDesk);
    }

    // ── T11.7: sensitive office changes need the user's own password again (ADR-034 rule 4) ──

    private UserService Users() =>
        new(_uowFactory, _passwordHasher, _currentUser, _currentWorkstation, new CreateUserRequestValidator(), TestSessions.Confirmations);

    public static TheoryData<string?> MissingOrForeignTokens() => new() { null, "", "not-a-token" };

    [Theory]
    [MemberData(nameof(MissingOrForeignTokens))]
    public async Task UserService_SensitiveChanges_WithoutAPasswordConfirmation_AreRefused(string? token)
    {
        var sut = Users();
        var operatorUser = await sut.CreateAsync(
            new CreateUserRequest("op9", "Operator Nine", "StrongPass1", UserRole.Operator), TestSessions.Confirm(_currentUser, _currentWorkstation));
        var id = operatorUser.Value.Id;

        (await sut.CreateAsync(new CreateUserRequest("op10", "Operator Ten", "StrongPass1", UserRole.Operator), token))
            .Error.ShouldBe(Errors.Auth.PasswordConfirmationRequired);
        (await sut.UpdateRoleAsync(id, UserRole.Admin, token)).Error.ShouldBe(Errors.Auth.PasswordConfirmationRequired);
        (await sut.ResetPasswordAsync(id, "NewTempPass8", token)).Error.ShouldBe(Errors.Auth.PasswordConfirmationRequired);
        (await sut.DeactivateAsync(id, token)).Error.ShouldBe(Errors.Auth.PasswordConfirmationRequired);
        (await sut.ReactivateAsync(id, token)).Error.ShouldBe(Errors.Auth.PasswordConfirmationRequired);

        _users.ShouldNotContain(u => u.UserName == "op10");
        _users.Single(u => u.Id == id).Role.ShouldBe(UserRole.Operator);
        _users.Single(u => u.Id == id).IsActive.ShouldBeTrue();
    }

    [Fact]
    public async Task UserService_AConfirmation_IsSpentByOneChange()
    {
        var sut = Users();
        var token = TestSessions.Confirm(_currentUser, _currentWorkstation);

        (await sut.CreateAsync(new CreateUserRequest("op11", "Operator", "StrongPass1", UserRole.Operator), token)).IsSuccess.ShouldBeTrue();
        (await sut.CreateAsync(new CreateUserRequest("op12", "Operator", "StrongPass1", UserRole.Operator), token))
            .Error.ShouldBe(Errors.Auth.PasswordConfirmationRequired);
    }

    [Fact]
    public async Task SettingsService_Save_WithoutAPasswordConfirmation_IsRefused()
    {
        var sut = new SettingsService(_settings, _uowFactory, _currentUser, _currentWorkstation,
            new UpdateSettingsRequestValidator(), TestSessions.Confirmations);
        var current = await sut.GetSettingsAsync();
        var request = new UpdateSettingsRequest(
            DefaultCooldownMinutes: current.DefaultCooldownMinutes + 60, MaxGroupSize: current.MaxGroupSize,
            DenialDedupMinutes: current.DenialDedupMinutes, PrefillCompanionsFromLastVisit: current.PrefillCompanionsFromLastVisit,
            DenialSoundEnabled: current.DenialSoundEnabled, MaxFailedLogins: current.MaxFailedLogins,
            LockoutMinutes: current.LockoutMinutes, AutoLockMinutes: current.AutoLockMinutes, ParkName: "Park",
            TimeZoneId: current.TimeZoneId, SuccessSoundEnabled: current.SuccessSoundEnabled,
            PrintEntryReceipt: current.PrintEntryReceipt);

        var result = await sut.UpdateSettingsAsync(request);

        result.Error.ShouldBe(Errors.Auth.PasswordConfirmationRequired);
        sut.InvalidateCache();
        (await sut.GetSettingsAsync()).DefaultCooldownMinutes.ShouldBe(current.DefaultCooldownMinutes);
    }

    [Fact]
    public async Task WorkstationService_TypeChangeWithoutConfirmation_IsRefused_ButARenameIsNot()
    {
        var sut = new WorkstationService(_uowFactory, _currentUser, _currentWorkstation, new UpdateWorkstationRequestValidator(), TestSessions.Confirmations);

        var typeChange = await sut.UpdateAsync(new UpdateWorkstationRequest(2, "Desk 2", WorkstationType.GamesDesk));
        var rename = await sut.UpdateAsync(new UpdateWorkstationRequest(2, "Desk Two", WorkstationType.EntryDesk));

        typeChange.Error.ShouldBe(Errors.Auth.PasswordConfirmationRequired);
        rename.IsSuccess.ShouldBeTrue();
        _workstations.Single(w => w.Id == 2).Type.ShouldBe(WorkstationType.EntryDesk);
    }

    // ── T11.9: a workstation never changes its own type (Osama, 2026-12-02) ──

    [Theory]
    [InlineData(WorkstationType.EntryDesk)]
    [InlineData(WorkstationType.GamesDesk)]
    public async Task WorkstationService_TheOfficeChangingItsOwnType_IsRefused(WorkstationType newType)
    {
        var sut = new WorkstationService(_uowFactory, _currentUser, _currentWorkstation, new UpdateWorkstationRequestValidator(), TestSessions.Confirmations);
        var token = TestSessions.Confirm(_currentUser, _currentWorkstation);

        var result = await sut.UpdateAsync(new UpdateWorkstationRequest(1, "Admin PC", newType), token);

        result.Error.ShouldBe(Errors.Workstation.CannotChangeOwnType);
        _workstations.Single(w => w.Id == 1).Type.ShouldBe(WorkstationType.Office);
        // The confirmation is not spent, so the admin can still use it for another change.
        (await sut.UpdateAsync(new UpdateWorkstationRequest(2, "Desk 2", WorkstationType.GamesDesk), token)).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task WorkstationService_RenamingItself_IsAllowed()
    {
        var sut = new WorkstationService(_uowFactory, _currentUser, _currentWorkstation, new UpdateWorkstationRequestValidator(), TestSessions.Confirmations);

        var result = await sut.UpdateAsync(new UpdateWorkstationRequest(1, "Main office", WorkstationType.Office));

        result.IsSuccess.ShouldBeTrue();
        _workstations.Single(w => w.Id == 1).DisplayName.ShouldBe("Main office");
    }
}
