using ParkGate.Application.CheckIn.DTOs;
using ParkGate.Application.CheckIn.Services;
using ParkGate.Application.CheckIn.Validators;
using ParkGate.Application.Common;
using ParkGate.Application.Security;
using ParkGate.Application.Tests.Common;
using ParkGate.Domain.Entities;
using ParkGate.Domain.Enums;
using ParkGate.Domain.Policies;
using ParkGate.Domain.ValueObjects;

namespace ParkGate.Application.Tests.CheckIn;

public sealed class CheckInServiceTests
{
    private readonly List<User> _users = [];
    private readonly List<Workstation> _workstations = [];
    private readonly List<Organization> _organizations = [];
    private readonly List<Beneficiary> _beneficiaries = [];
    private readonly List<EntryAttempt> _attempts = [];
    private readonly List<AgeCategory> _categories = [];
    private readonly FakeAppSettingRepository _settings = new();
    private readonly CurrentUserContext _currentUser = TestSessions.OnEntryDesk();
    private readonly CurrentWorkstationContext _currentWorkstation = new("DESK-01");
    private readonly SupervisorApprovalStore _approvals = new();
    private readonly FakeUnitOfWorkFactory _uowFactory;
    private readonly IEntryEligibilityPolicy _policy = new RollingWindowEligibilityPolicy();

    private readonly CheckInService _sut;
    private readonly Organization _org;
    private readonly AgeCategory _childCategory;
    private readonly AgeCategory _adultCategory;

    public CheckInServiceTests()
    {
        _org = new Organization("SOC", "صندوق التضامن", cooldownMinutes: 720, isDefault: true, isActive: true);
        typeof(Organization).GetProperty(nameof(Organization.Id))!.SetValue(_org, 1);
        _organizations.Add(_org);

        _childCategory = new AgeCategory("أطفال", "من 3 إلى 12 سنة", sortOrder: 1, isActive: true);
        typeof(AgeCategory).GetProperty(nameof(AgeCategory.Id))!.SetValue(_childCategory, 1);
        _adultCategory = new AgeCategory("بالغون", "فوق 12 سنة", sortOrder: 2, isActive: true);
        typeof(AgeCategory).GetProperty(nameof(AgeCategory.Id))!.SetValue(_adultCategory, 2);
        _categories.AddRange([_childCategory, _adultCategory]);

        var workstation = new Workstation("DESK-01", "Desk 1", WorkstationType.EntryDesk);
        typeof(Workstation).GetProperty(nameof(Workstation.Id))!.SetValue(workstation, 1);
        _workstations.Add(workstation);
        _currentWorkstation.SetWorkstation(workstation);

        var operatorUser = new User("operator1", "Desk Operator", "hash", UserRole.Operator);
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(operatorUser, 1);
        var supervisorUser = new User("supervisor1", "Park Supervisor", "hash", UserRole.Supervisor);
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(supervisorUser, 2);
        _users.AddRange([operatorUser, supervisorUser]);

        _currentUser.SetUser(operatorUser);

        _uowFactory = new FakeUnitOfWorkFactory(
            _users,
            _workstations,
            _settings,
            _organizations,
            _beneficiaries,
            _attempts,
            _categories);

        _sut = new CheckInService(
            _uowFactory,
            _policy,
            _currentUser,
            _currentWorkstation, TestSettings.Over(_settings), _approvals,
            new RecordEntryRequestValidator(),
            new OverrideEntryRequestValidator(),
            new VoidEntryRequestValidator());
    }

    [Fact]
    public async Task RecordEntryAsync_WhenEligible_ShouldGrantEntryAndCalculateTotalPersons()
    {
        var holder = new Beneficiary(Guid.NewGuid(), _org.Id, CardNumber.Create("CARD-1"), "Ali Salem", PhoneNumber.Create("0912345678"));
        _beneficiaries.Add(holder);

        var companions = new List<CompanionRequestDto>
        {
            new(_childCategory.Id, 2),
            new(_adultCategory.Id, 1)
        };

        var request = new RecordEntryRequest(holder.Id, companions);
        var result = await _sut.RecordEntryAsync(request);

        result.IsSuccess.ShouldBeTrue();
        result.Value.Result.ShouldBe(EntryResult.Allowed);
        result.Value.TotalPersons.ShouldBe(4); // 1 holder + 2 children + 1 adult (BR-08)

        holder.LastGrantedEntryUtc.ShouldBe(_uowFactory.CurrentUow.CurrentDbTime);
        _attempts.Count.ShouldBe(1);
        _attempts[0].Result.ShouldBe(EntryResult.Allowed);
        _uowFactory.CurrentUow.AuditRowsAtLastSave.ShouldContain(w => w.Action == "EntryGranted");
    }

    [Fact]
    public async Task RecordEntryAsync_WhenGroupSizeExceedsMax_ShouldReturnError()
    {
        var holder = new Beneficiary(Guid.NewGuid(), _org.Id, CardNumber.Create("CARD-1"), "Ali Salem", PhoneNumber.Create("0912345678"));
        _beneficiaries.Add(holder);

        // 10 companions + 1 holder = 11 persons (exceeds default MaxGroupSize 10)
        var companions = new List<CompanionRequestDto>
        {
            new(_childCategory.Id, 10)
        };

        var request = new RecordEntryRequest(holder.Id, companions);
        var result = await _sut.RecordEntryAsync(request);

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(Errors.CheckIn.ExceedsMaxGroupSize.Code);
    }

    [Fact]
    public async Task RecordEntryAsync_WhenCooldownActive_ShouldDenyAndApplyDedupe()
    {
        var holder = new Beneficiary(Guid.NewGuid(), _org.Id, CardNumber.Create("CARD-1"), "Ali Salem", PhoneNumber.Create("0912345678"));
        // Last granted 1 hour ago (within 12h cooldown)
        holder.RecordGrantedEntry(_uowFactory.CurrentUow.CurrentDbTime.AddHours(-1));
        _beneficiaries.Add(holder);

        var request = new RecordEntryRequest(holder.Id);

        // Attempt 1: Denied and logged
        var result1 = await _sut.RecordEntryAsync(request);
        result1.IsFailure.ShouldBeTrue();
        result1.Error.Code.ShouldBe(Errors.CheckIn.CooldownActive.Code);
        _attempts.Count.ShouldBe(1);
        _attempts[0].Result.ShouldBe(EntryResult.Denied);

        // Attempt 2 immediately after: Denied, but dedupe skips inserting duplicate row (BR-10)
        var result2 = await _sut.RecordEntryAsync(request);
        result2.IsFailure.ShouldBeTrue();
        result2.Error.Code.ShouldBe(Errors.CheckIn.CooldownActive.Code);
        _attempts.Count.ShouldBe(1); // Deduped! Still 1 attempt
    }

    [Fact]
    public async Task OverrideEntryAsync_WhenApprovedBySupervisor_ShouldGrantOverriddenEntry()
    {
        _currentUser.SetUser(2, "supervisor1", "Park Supervisor", UserRole.Supervisor);

        var holder = new Beneficiary(Guid.NewGuid(), _org.Id, CardNumber.Create("CARD-1"), "Ali Salem", PhoneNumber.Create("0912345678"));
        holder.RecordGrantedEntry(_uowFactory.CurrentUow.CurrentDbTime.AddHours(-1));
        _beneficiaries.Add(holder);

        var request = new OverrideEntryRequest(holder.Id, "Special visit authorized by management", SupervisorApprovalToken: Approval());
        var result = await _sut.OverrideEntryAsync(request);

        result.IsSuccess.ShouldBeTrue();
        result.Value.Result.ShouldBe(EntryResult.Overridden);
        holder.LastGrantedEntryUtc.ShouldBe(_uowFactory.CurrentUow.CurrentDbTime);
        _uowFactory.CurrentUow.AuditRowsAtLastSave.ShouldContain(w => w.Action == "EntryOverridden");
    }

    [Fact]
    public async Task OverrideEntryAsync_WhenHolderBlocked_ShouldRejectOverride()
    {
        _currentUser.SetUser(2, "supervisor1", "Park Supervisor", UserRole.Supervisor);

        var holder = new Beneficiary(Guid.NewGuid(), _org.Id, CardNumber.Create("CARD-1"), "Ali Salem", PhoneNumber.Create("0912345678"));
        holder.Block("Card stolen reported");
        _beneficiaries.Add(holder);

        var request = new OverrideEntryRequest(holder.Id, "Attempting override on blocked card", SupervisorApprovalToken: Approval());
        var result = await _sut.OverrideEntryAsync(request);

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(Errors.CheckIn.OverrideNotAllowed.Code);
    }

    [Fact]
    public async Task VoidEntryAsync_ShouldMarkVoidedAndRecalculateLastGrantedUtc()
    {
        _currentUser.SetUser(2, "supervisor1", "Park Supervisor", UserRole.Supervisor);

        var holder = new Beneficiary(Guid.NewGuid(), _org.Id, CardNumber.Create("CARD-1"), "Ali Salem", PhoneNumber.Create("0912345678"));
        _beneficiaries.Add(holder);

        var entry1Time = _uowFactory.CurrentUow.CurrentDbTime.AddDays(-2);
        var entry2Time = _uowFactory.CurrentUow.CurrentDbTime.AddHours(-1);

        var attempt1 = EntryAttempt.CreateAllowed(
            Guid.NewGuid(), holder.Id, _org.Id, entry1Time, DateOnly.FromDateTime(entry1Time),
            720, entry1Time.AddHours(12), 1, 1, EntryChannel.Desk);

        var attempt2 = EntryAttempt.CreateAllowed(
            Guid.NewGuid(), holder.Id, _org.Id, entry2Time, DateOnly.FromDateTime(entry2Time),
            720, entry2Time.AddHours(12), 1, 1, EntryChannel.Desk);

        holder.RecordGrantedEntry(entry2Time);
        _attempts.AddRange([attempt1, attempt2]);

        // Void the latest entry
        var voidRequest = new VoidEntryRequest(attempt2.Id, "Operator recorded wrong beneficiary");
        var result = await _sut.VoidEntryAsync(voidRequest, Approval());

        result.IsSuccess.ShouldBeTrue();
        attempt2.IsVoided.ShouldBeTrue();
        attempt2.VoidReason.ShouldBe("Operator recorded wrong beneficiary");

        // Recalculates to entry1Time (BR-13)
        holder.LastGrantedEntryUtc.ShouldBe(entry1Time);
        _uowFactory.CurrentUow.AuditRowsAtLastSave.ShouldContain(w => w.Action == "EntryVoided");
    }

    [Fact]
    public async Task VoidEntryAsync_WhenOperatorLoggedInWithSupervisorId_ShouldSucceed()
    {
        _currentUser.SetUser(1, "operator1", "Park Operator", UserRole.Operator);

        var supervisor = new User("supervisor1", "Park Supervisor", "hash", UserRole.Supervisor);
        _uowFactory.CurrentUow.Users.Add(supervisor);

        var holder = new Beneficiary(Guid.NewGuid(), _org.Id, CardNumber.Create("CARD-1"), "Ali Salem", PhoneNumber.Create("0912345678"));
        _beneficiaries.Add(holder);

        var entryTime = _uowFactory.CurrentUow.CurrentDbTime.AddHours(-1);
        var attempt = EntryAttempt.CreateAllowed(
            Guid.NewGuid(), holder.Id, _org.Id, entryTime, DateOnly.FromDateTime(entryTime),
            720, entryTime.AddHours(12), 1, 1, EntryChannel.Desk);

        holder.RecordGrantedEntry(entryTime);
        _attempts.Add(attempt);

        var voidRequest = new VoidEntryRequest(attempt.Id, "Operator called supervisor to void");
        var result = await _sut.VoidEntryAsync(voidRequest, approvalToken: _approvals.Issue(supervisor.Id, 1));

        result.IsSuccess.ShouldBeTrue();
        attempt.IsVoided.ShouldBeTrue();
        attempt.VoidedByUserId.ShouldBe(supervisor.Id);
        holder.LastGrantedEntryUtc.ShouldBeNull();
        _uowFactory.CurrentUow.AuditRowsAtLastSave.ShouldContain(w => w.Action == "EntryVoided" && w.UserId == supervisor.Id);
    }

    [Fact]
    public async Task GetTodayDeskEntriesAsync_ShouldReturnSummaryAndCounts()
    {
        var today = DateOnly.FromDateTime(_uowFactory.CurrentUow.CurrentDbTime);
        var attemptAllowed = EntryAttempt.CreateAllowed(
            Guid.NewGuid(), Guid.NewGuid(), _org.Id, _uowFactory.CurrentUow.CurrentDbTime, today,
            720, _uowFactory.CurrentUow.CurrentDbTime.AddHours(12), 1, 1, EntryChannel.Desk,
            [new EntryAttemptCompanion(_childCategory.Id, 2)]);

        var attemptDenied = EntryAttempt.CreateDenied(
            Guid.NewGuid(), Guid.NewGuid(), _org.Id, _uowFactory.CurrentUow.CurrentDbTime, today,
            DenialReason.CooldownActive, 720, null, 1, 1, EntryChannel.Desk);

        _attempts.AddRange([attemptAllowed, attemptDenied]);

        var result = await _sut.GetTodayDeskEntriesAsync(1);

        result.IsSuccess.ShouldBeTrue();
        result.Value.TotalGranted.ShouldBe(1);
        result.Value.TotalDenied.ShouldBe(1);
        result.Value.TotalPersons.ShouldBe(3); // 1 holder + 2 children
        result.Value.PersonsPerCategory.ShouldContain(c => c.AgeCategoryId == _childCategory.Id && c.Count == 2);
    }

    // ── R3.2: supervisor approval is a single-use token, not a trusted id ───

    private Beneficiary HolderInCooldown(string card)
    {
        var holder = new Beneficiary(Guid.NewGuid(), _org.Id, CardNumber.Create(card), "Ali Salem", PhoneNumber.Create("0912345678"));
        holder.RecordGrantedEntry(_uowFactory.CurrentUow.CurrentDbTime.AddHours(-1));
        _beneficiaries.Add(holder);
        return holder;
    }

    [Fact]
    public async Task OverrideEntryAsync_AsOperatorWithMadeUpToken_IsRejected()
    {
        var holder = HolderInCooldown("CARD-FAKE");

        var result = await _sut.OverrideEntryAsync(new OverrideEntryRequest(holder.Id, "حالة خاصة جدا", SupervisorApprovalToken: "2"));

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(Errors.Auth.SupervisorRequired.Code);
        _attempts.ShouldBeEmpty();
    }

    [Fact]
    public async Task OverrideEntryAsync_TokenUsedTwice_SecondOverrideIsRejected()
    {
        var first = HolderInCooldown("CARD-TOK1");
        var second = HolderInCooldown("CARD-TOK2");
        var token = _approvals.Issue(2, 1);

        var used = await _sut.OverrideEntryAsync(new OverrideEntryRequest(first.Id, "حالة خاصة جدا", SupervisorApprovalToken: token));
        var reused = await _sut.OverrideEntryAsync(new OverrideEntryRequest(second.Id, "حالة خاصة جدا", SupervisorApprovalToken: token));

        used.IsSuccess.ShouldBeTrue();
        used.Value.Result.ShouldBe(EntryResult.Overridden);
        reused.IsFailure.ShouldBeTrue();
        reused.Error.Code.ShouldBe(Errors.Auth.SupervisorRequired.Code);
    }

    [Fact]
    public async Task OverrideEntryAsync_ApprovedBySupervisorToken_RecordsThatSupervisor()
    {
        var holder = HolderInCooldown("CARD-TOK3");

        var result = await _sut.OverrideEntryAsync(new OverrideEntryRequest(holder.Id, "حالة خاصة جدا", SupervisorApprovalToken: _approvals.Issue(2, 1)));

        result.IsSuccess.ShouldBeTrue();
        _attempts.Single().OverrideByUserId.ShouldBe(2);
        _attempts.Single().UserId.ShouldBe(1); // the signed-in operator still records the entry
    }

    [Fact]
    public async Task OverrideEntryAsync_InvalidReason_DoesNotSpendTheToken()
    {
        var holder = HolderInCooldown("CARD-TOK4");
        var token = _approvals.Issue(2, 1);

        var invalid = await _sut.OverrideEntryAsync(new OverrideEntryRequest(holder.Id, "قصير", SupervisorApprovalToken: token));
        var retried = await _sut.OverrideEntryAsync(new OverrideEntryRequest(holder.Id, "حالة خاصة جدا", SupervisorApprovalToken: token));

        invalid.IsFailure.ShouldBeTrue();
        retried.IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task VoidEntryAsync_WithTokenIssuedOnAnotherDesk_IsRejected()
    {
        var now = _uowFactory.CurrentUow.CurrentDbTime;
        var attempt = EntryAttempt.CreateAllowed(
            Guid.NewGuid(), Guid.NewGuid(), _org.Id, now, DateOnly.FromDateTime(now), 720, now.AddHours(12), 1, 1, EntryChannel.Desk);
        _attempts.Add(attempt);

        var result = await _sut.VoidEntryAsync(new VoidEntryRequest(attempt.Id, "إدخال بالخطأ"), approvalToken: _approvals.Issue(2, workstationId: 99));

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(Errors.Auth.SupervisorRequired.Code);
        attempt.IsVoided.ShouldBeFalse();
    }

    // ── R3.6: settings come from the cached settings service ────────────────

    [Fact]
    public async Task RecordEntryAsync_UsesGroupLimitFromSettingsService()
    {
        // The store says 10 (default); the settings service says 2. Check-in must follow the service.
        var settings = new StubSettingsService();
        settings.Current = settings.Current with { MaxGroupSize = 2 };
        var sut = new CheckInService(
            _uowFactory, _policy, _currentUser, _currentWorkstation, settings, _approvals,
            new RecordEntryRequestValidator(), new OverrideEntryRequestValidator(), new VoidEntryRequestValidator());
        var holder = new Beneficiary(Guid.NewGuid(), _org.Id, CardNumber.Create("CARD-SET"), "Ali Salem", PhoneNumber.Create("0912345678"));
        _beneficiaries.Add(holder);

        var result = await sut.RecordEntryAsync(new RecordEntryRequest(holder.Id, [new CompanionRequestDto(_childCategory.Id, 2)]));

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(Errors.CheckIn.ExceedsMaxGroupSize.Code);
    }

    // ── R3.5: the audit row commits with the change it describes ────────────

    [Fact]
    public async Task RecordEntryAsync_WhenGranted_AuditRowIsCommittedInTheSameUnitOfWork()
    {
        var holder = new Beneficiary(Guid.NewGuid(), _org.Id, CardNumber.Create("CARD-ATOM1"), "Ali Salem", PhoneNumber.Create("0912345678"));
        _beneficiaries.Add(holder);

        var result = await _sut.RecordEntryAsync(new RecordEntryRequest(holder.Id));

        result.IsSuccess.ShouldBeTrue();
        _uowFactory.CurrentUow.AuditActionsAtCommit.ShouldContain("EntryGranted");
    }

    [Fact]
    public async Task OverrideEntryAsync_AuditRowIsCommittedInTheSameUnitOfWork()
    {
        _currentUser.SetUser(2, "supervisor1", "Park Supervisor", UserRole.Supervisor);
        var holder = new Beneficiary(Guid.NewGuid(), _org.Id, CardNumber.Create("CARD-ATOM2"), "Ali Salem", PhoneNumber.Create("0912345678"));
        holder.RecordGrantedEntry(_uowFactory.CurrentUow.CurrentDbTime.AddHours(-1));
        _beneficiaries.Add(holder);

        var result = await _sut.OverrideEntryAsync(new OverrideEntryRequest(holder.Id, "حالة خاصة جدا", SupervisorApprovalToken: Approval()));

        result.IsSuccess.ShouldBeTrue();
        _uowFactory.CurrentUow.AuditActionsAtCommit.ShouldContain("EntryOverridden");
    }

    [Fact]
    public async Task VoidEntryAsync_AuditRowIsCommittedInTheSameUnitOfWork()
    {
        _currentUser.SetUser(2, "supervisor1", "Park Supervisor", UserRole.Supervisor);
        var now = _uowFactory.CurrentUow.CurrentDbTime;
        var holder = new Beneficiary(Guid.NewGuid(), _org.Id, CardNumber.Create("CARD-ATOM3"), "Ali Salem", PhoneNumber.Create("0912345678"));
        holder.RecordGrantedEntry(now);
        _beneficiaries.Add(holder);
        var attempt = EntryAttempt.CreateAllowed(
            Guid.NewGuid(), holder.Id, _org.Id, now, DateOnly.FromDateTime(now), 720, now.AddHours(12), 1, 1, EntryChannel.Desk);
        _attempts.Add(attempt);

        var result = await _sut.VoidEntryAsync(new VoidEntryRequest(attempt.Id, "إدخال بالخطأ"), Approval());

        result.IsSuccess.ShouldBeTrue();
        _uowFactory.CurrentUow.AuditActionsAtCommit.ShouldContain("EntryVoided");
    }

    // ── R3.4: audit details are serialized, not interpolated ────────────────

    [Fact]
    public async Task OverrideEntryAsync_ReasonWithQuoteAndBackslash_WritesValidAuditJson()
    {
        _currentUser.SetUser(2, "supervisor1", "Park Supervisor", UserRole.Supervisor);
        var holder = new Beneficiary(Guid.NewGuid(), _org.Id, CardNumber.Create("CARD-JSON"), "Ali Salem", PhoneNumber.Create("0912345678"));
        holder.RecordGrantedEntry(_uowFactory.CurrentUow.CurrentDbTime.AddHours(-1));
        _beneficiaries.Add(holder);
        const string reason = "قال \"نعم\" عند C:\\الباب";

        var result = await _sut.OverrideEntryAsync(new OverrideEntryRequest(holder.Id, reason, SupervisorApprovalToken: Approval()));

        result.IsSuccess.ShouldBeTrue();
        var details = _uowFactory.CurrentUow.AuditLogRows.First(w => w.Action == "EntryOverridden").DetailsJson;
        using var json = System.Text.Json.JsonDocument.Parse(details!);
        json.RootElement.GetProperty("Reason").GetString().ShouldBe(reason);
        json.RootElement.GetProperty("TotalPersons").GetInt32().ShouldBe(1);
    }

    [Fact]
    public async Task VoidEntryAsync_ReasonWithQuoteAndBackslash_WritesValidAuditJson()
    {
        _currentUser.SetUser(2, "supervisor1", "Park Supervisor", UserRole.Supervisor);
        var now = _uowFactory.CurrentUow.CurrentDbTime;
        var holder = new Beneficiary(Guid.NewGuid(), _org.Id, CardNumber.Create("CARD-VOIDJSON"), "Ali Salem", PhoneNumber.Create("0912345678"));
        holder.RecordGrantedEntry(now);
        _beneficiaries.Add(holder);
        var attempt = EntryAttempt.CreateAllowed(
            Guid.NewGuid(), holder.Id, _org.Id, now, DateOnly.FromDateTime(now), 720, now.AddHours(12), 1, 1, EntryChannel.Desk);
        _attempts.Add(attempt);
        const string reason = "خطأ \"إدخال\" \\ مكرر";

        var result = await _sut.VoidEntryAsync(new VoidEntryRequest(attempt.Id, reason), Approval());

        result.Error.Code.ShouldBe(Error.None.Code);
        var details = _uowFactory.CurrentUow.AuditLogRows.First(w => w.Action == "EntryVoided").DetailsJson;
        using var json = System.Text.Json.JsonDocument.Parse(details!);
        json.RootElement.GetProperty("Reason").GetString().ShouldBe(reason);
    }

    // ── R3.3: no silent fallback to user or workstation id 1 ────────────────

    [Fact]
    public async Task RecordEntryAsync_WhenWorkstationNotRegistered_ReturnsWorkstationNotFoundAndRecordsNothing()
    {
        var holder = new Beneficiary(Guid.NewGuid(), _org.Id, CardNumber.Create("CARD-NOWS"), "Ali Salem", PhoneNumber.Create("0912345678"));
        _beneficiaries.Add(holder);
        _currentWorkstation.Clear();

        var result = await _sut.RecordEntryAsync(new RecordEntryRequest(holder.Id));

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(Errors.Auth.WorkstationNotFound.Code);
        _attempts.ShouldBeEmpty();
        holder.LastGrantedEntryUtc.ShouldBeNull();
    }

    [Fact]
    public async Task OverrideEntryAsync_WhenWorkstationNotRegistered_ReturnsWorkstationNotFound()
    {
        var holder = new Beneficiary(Guid.NewGuid(), _org.Id, CardNumber.Create("CARD-NOWS2"), "Ali Salem", PhoneNumber.Create("0912345678"));
        _beneficiaries.Add(holder);
        _currentWorkstation.Clear();

        var result = await _sut.OverrideEntryAsync(new OverrideEntryRequest(holder.Id, "حالة خاصة جدا", SupervisorApprovalToken: _approvals.Issue(2, 1)));

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(Errors.Auth.WorkstationNotFound.Code);
        _attempts.ShouldBeEmpty();
    }

    [Fact]
    public async Task OverrideEntryAsync_WhenNobodyIsSignedIn_ReturnsUnauthorized()
    {
        var holder = new Beneficiary(Guid.NewGuid(), _org.Id, CardNumber.Create("CARD-NOUSER"), "Ali Salem", PhoneNumber.Create("0912345678"));
        _beneficiaries.Add(holder);
        _currentUser.Clear();

        var result = await _sut.OverrideEntryAsync(new OverrideEntryRequest(holder.Id, "حالة خاصة جدا", SupervisorApprovalToken: _approvals.Issue(2, 1)));

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(Errors.General.Unauthorized.Code);
        _attempts.ShouldBeEmpty();
    }

    [Fact]
    public async Task VoidEntryAsync_WithSupervisorButNobodySignedIn_ReturnsUnauthorized()
    {
        _currentUser.Clear();

        var result = await _sut.VoidEntryAsync(new VoidEntryRequest(Guid.NewGuid(), "إدخال بالخطأ"), approvalToken: _approvals.Issue(2, 1));

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(Errors.General.Unauthorized.Code);
    }

    [Fact]
    public async Task GetTodayDeskEntriesAsync_WhenNoWorkstationGivenOrRegistered_ReturnsWorkstationNotFound()
    {
        _currentWorkstation.Clear();

        var result = await _sut.GetTodayDeskEntriesAsync();

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(Errors.Auth.WorkstationNotFound.Code);
    }

    [Fact]
    public async Task GetTodayDeskEntriesAsync_WithMoreAttemptsThanTheGridShows_CountsEveryAttempt()
    {
        // R3.1: totals used to be computed from the 50 newest rows only.
        var now = _uowFactory.CurrentUow.CurrentDbTime;
        var today = DateOnly.FromDateTime(now);
        for (var i = 0; i < 60; i++)
        {
            _attempts.Add(EntryAttempt.CreateAllowed(
                Guid.NewGuid(), Guid.NewGuid(), _org.Id, now.AddMinutes(-i), today,
                720, now.AddHours(12), 1, 1, EntryChannel.Desk,
                [new EntryAttemptCompanion(_childCategory.Id, 1)]));
        }

        var result = await _sut.GetTodayDeskEntriesAsync(1);

        result.IsSuccess.ShouldBeTrue();
        result.Value.TotalGranted.ShouldBe(60);
        result.Value.TotalPersons.ShouldBe(120);
        result.Value.PersonsPerCategory.ShouldContain(c => c.AgeCategoryId == _childCategory.Id && c.Count == 60);
        result.Value.RecentAttempts.Count.ShouldBe(20);
    }

    // ── R5.18: every entry operation is traced with who, when and the full context ────────────

    [Fact]
    public async Task Audit_EntryGranted_NamesTheVisitorCompanionsDayAndOperator()
    {
        var holder = new Beneficiary(Guid.NewGuid(), _org.Id, CardNumber.Create("CARD-AUD1"), "Ali Salem", PhoneNumber.Create("0912345678"));
        _beneficiaries.Add(holder);

        await _sut.RecordEntryAsync(new RecordEntryRequest(holder.Id, [new(_childCategory.Id, 2)]));

        var d = AuditDetailsOf(_uowFactory.CurrentUow.AuditLogRows.Single(r => r.Action == "EntryGranted"));
        ShouldHaveFields(d, "BeneficiaryId", "CardNumber", "HolderName", "OrganizationId", "BusinessDate", "TotalPersons", "Companions", "Channel", "OperatorUserId");
        d.GetProperty("TotalPersons").GetInt32().ShouldBe(3);
        d.GetProperty("Companions").GetArrayLength().ShouldBe(1);
    }

    [Fact]
    public async Task Audit_EntryOverridden_RecordsOperatorApproverAndReason()
    {
        var holder = HolderInCooldown("CARD-AUD2");

        await _sut.OverrideEntryAsync(new OverrideEntryRequest(holder.Id, "حالة خاصة جدا", SupervisorApprovalToken: _approvals.Issue(2, 1)));

        var d = AuditDetailsOf(_uowFactory.CurrentUow.AuditLogRows.Single(r => r.Action == "EntryOverridden"));
        ShouldHaveFields(d, "BeneficiaryId", "CardNumber", "HolderName", "OrganizationId", "BusinessDate", "TotalPersons", "Reason");
        d.GetProperty("OperatorUserId").GetInt32().ShouldBe(1);
        d.GetProperty("ApprovedByUserId").GetInt32().ShouldBe(2);
    }

    [Fact]
    public async Task Audit_EntryVoided_RecordsTheOriginalEntryOperatorApproverAndReason()
    {
        var holder = new Beneficiary(Guid.NewGuid(), _org.Id, CardNumber.Create("CARD-AUD3"), "Ali Salem", PhoneNumber.Create("0912345678"));
        _beneficiaries.Add(holder);
        var at = _uowFactory.CurrentUow.CurrentDbTime.AddHours(-1);
        var attempt = EntryAttempt.CreateAllowed(Guid.NewGuid(), holder.Id, _org.Id, at, DateOnly.FromDateTime(at), 720, at.AddHours(12), 1, 1, EntryChannel.Desk);
        _attempts.Add(attempt);

        await _sut.VoidEntryAsync(new VoidEntryRequest(attempt.Id, "Wrong visitor recorded"), _approvals.Issue(2, 1));

        var d = AuditDetailsOf(_uowFactory.CurrentUow.AuditLogRows.Single(r => r.Action == "EntryVoided"));
        ShouldHaveFields(d, "BeneficiaryId", "CardNumber", "HolderName", "OrganizationId", "BusinessDate", "AttemptedAtUtc", "OriginalResult", "TotalPersons", "Reason", "VoidedGiftReceipts");
        d.GetProperty("OperatorUserId").GetInt32().ShouldBe(1);
        d.GetProperty("ApprovedByUserId").GetInt32().ShouldBe(2);
    }

    private static System.Text.Json.JsonElement AuditDetailsOf(AuditLog row)
    {
        row.DetailsJson.ShouldNotBeNull($"{row.Action} has no details");
        return System.Text.Json.JsonDocument.Parse(row.DetailsJson).RootElement;
    }

    private static void ShouldHaveFields(System.Text.Json.JsonElement details, params string[] names)
    {
        foreach (var name in names)
        {
            details.TryGetProperty(name, out _).ShouldBeTrue($"missing {name} in {details}");
        }
    }

    // ── F8, BR-27: entry days ───────────────────────────────────────────────

    [Fact]
    public async Task RecordEntryAsync_NotAnEntryDay_IsDeniedWithDayNotAllowed()
    {
        _org.SetEntryDays(WeekDays.Thursday, giftAnyDay: false);
        var holder = new Beneficiary(Guid.NewGuid(), _org.Id, CardNumber.Create("CARD-DAY"), "Ali Salem", PhoneNumber.Create("0912345678"));
        _beneficiaries.Add(holder);

        var result = await _sut.RecordEntryAsync(new RecordEntryRequest(holder.Id, []));

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(Errors.CheckIn.DayNotAllowed.Code);
        _attempts.ShouldContain(a => a.Result == EntryResult.Denied && a.DenialReason == DenialReason.DayNotAllowed);
        holder.LastGrantedEntryUtc.ShouldBeNull();
    }

    [Fact]
    public async Task RecordEntryAsync_OnAnEntryDay_IsGranted()
    {
        _org.SetEntryDays(WeekDays.Monday | WeekDays.Thursday, giftAnyDay: false);
        var holder = new Beneficiary(Guid.NewGuid(), _org.Id, CardNumber.Create("CARD-DAY"), "Ali Salem", PhoneNumber.Create("0912345678"));
        _beneficiaries.Add(holder);

        var result = await _sut.RecordEntryAsync(new RecordEntryRequest(holder.Id, []));

        result.IsSuccess.ShouldBeTrue();
        result.Value.Result.ShouldBe(EntryResult.Allowed);
    }

    [Fact]
    public async Task OverrideEntryAsync_NotAnEntryDay_SupervisorCanLetTheHolderIn()
    {
        _currentUser.SetUser(2, "supervisor1", "Park Supervisor", UserRole.Supervisor);
        _org.SetEntryDays(WeekDays.Thursday, giftAnyDay: false);
        var holder = new Beneficiary(Guid.NewGuid(), _org.Id, CardNumber.Create("CARD-DAY"), "Ali Salem", PhoneNumber.Create("0912345678"));
        _beneficiaries.Add(holder);

        var result = await _sut.OverrideEntryAsync(new OverrideEntryRequest(holder.Id, "Visit agreed with the fund", SupervisorApprovalToken: Approval()));

        result.IsSuccess.ShouldBeTrue();
        result.Value.Result.ShouldBe(EntryResult.Overridden);
    }

    [Fact]
    public async Task OverrideEntryAsync_BlockedHolderOnAnotherDay_StaysRefused()
    {
        _currentUser.SetUser(2, "supervisor1", "Park Supervisor", UserRole.Supervisor);
        _org.SetEntryDays(WeekDays.Thursday, giftAnyDay: false);
        var holder = new Beneficiary(Guid.NewGuid(), _org.Id, CardNumber.Create("CARD-DAY"), "Ali Salem", PhoneNumber.Create("0912345678"));
        holder.Block("Card stolen reported");
        _beneficiaries.Add(holder);

        var result = await _sut.OverrideEntryAsync(new OverrideEntryRequest(holder.Id, "Attempting override on blocked card", SupervisorApprovalToken: Approval()));

        result.Error.Code.ShouldBe(Errors.CheckIn.OverrideNotAllowed.Code);
    }

    /// <summary>On a desk a supervisor action always needs a fresh approval (ADR-034).</summary>
    private string Approval() => _approvals.Issue(2, 1);

    // ── T11.3: on a desk every supervisor action asks for a fresh approval, even from a supervisor ──

    [Theory]
    [InlineData(UserRole.Supervisor)]
    [InlineData(UserRole.Admin)]
    public async Task OverrideEntryAsync_SupervisorLoggedInOnAnEntryDesk_WithoutApproval_IsRefused(UserRole role)
    {
        _currentUser.SetUser(2, "supervisor1", "Park Supervisor", role);
        var holder = new Beneficiary(Guid.NewGuid(), _org.Id, CardNumber.Create("CARD-T113"), "Ali Salem", PhoneNumber.Create("0912345678"));
        holder.RecordGrantedEntry(_uowFactory.CurrentUow.CurrentDbTime.AddHours(-1));
        _beneficiaries.Add(holder);

        var result = await _sut.OverrideEntryAsync(new OverrideEntryRequest(holder.Id, "حالة خاصة جدا"));

        result.Error.Code.ShouldBe(Errors.Auth.SupervisorRequired.Code);
        _attempts.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(UserRole.Supervisor)]
    [InlineData(UserRole.Admin)]
    public async Task VoidEntryAsync_SupervisorLoggedInOnAnEntryDesk_WithoutApproval_IsRefused(UserRole role)
    {
        _currentUser.SetUser(2, "supervisor1", "Park Supervisor", role);
        var attempt = GrantedAttemptNow("CARD-T113V");

        var result = await _sut.VoidEntryAsync(new VoidEntryRequest(attempt.Id, "إدخال بالخطأ"));

        result.Error.Code.ShouldBe(Errors.General.Forbidden.Code);
        attempt.IsVoided.ShouldBeFalse();
    }

    [Fact]
    public async Task OverrideAndVoid_SupervisorLoggedInOnAnEntryDesk_WithApproval_RecordTheApprover()
    {
        _currentUser.SetUser(2, "supervisor1", "Park Supervisor", UserRole.Supervisor);
        var holder = new Beneficiary(Guid.NewGuid(), _org.Id, CardNumber.Create("CARD-T113A"), "Ali Salem", PhoneNumber.Create("0912345678"));
        holder.RecordGrantedEntry(_uowFactory.CurrentUow.CurrentDbTime.AddHours(-1));
        _beneficiaries.Add(holder);

        var overridden = await _sut.OverrideEntryAsync(new OverrideEntryRequest(holder.Id, "حالة خاصة جدا", SupervisorApprovalToken: Approval()));
        var voided = await _sut.VoidEntryAsync(new VoidEntryRequest(overridden.Value.AttemptId, "إدخال بالخطأ"), Approval());

        overridden.IsSuccess.ShouldBeTrue();
        voided.IsSuccess.ShouldBeTrue();
        _attempts.Single(a => a.Id == overridden.Value.AttemptId).VoidedByUserId.ShouldBe(2);
    }

    private EntryAttempt GrantedAttemptNow(string card)
    {
        var now = _uowFactory.CurrentUow.CurrentDbTime;
        var holder = new Beneficiary(Guid.NewGuid(), _org.Id, CardNumber.Create(card), "Ali Salem", PhoneNumber.Create("0912345678"));
        holder.RecordGrantedEntry(now);
        _beneficiaries.Add(holder);
        var attempt = EntryAttempt.CreateAllowed(
            Guid.NewGuid(), holder.Id, _org.Id, now, DateOnly.FromDateTime(now), 720, now.AddHours(12), 1, 1, EntryChannel.Desk);
        _attempts.Add(attempt);
        return attempt;
    }
}
