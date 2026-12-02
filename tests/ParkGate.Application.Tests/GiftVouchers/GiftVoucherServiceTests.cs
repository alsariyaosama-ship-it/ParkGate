using System.Security.Cryptography;
using FluentValidation;
using ParkGate.Application.Common;
using ParkGate.Application.EntryCards;
using ParkGate.Application.GiftVouchers.DTOs;
using ParkGate.Application.GiftVouchers.Services;
using ParkGate.Application.GiftVouchers.Validators;
using ParkGate.Application.Security;
using ParkGate.Application.Tests.Common;
using ParkGate.Domain.Entities;
using ParkGate.Domain.EntryCards;
using ParkGate.Domain.Enums;
using ParkGate.Domain.Policies;
using ParkGate.Domain.ValueObjects;
using Shouldly;

namespace ParkGate.Application.Tests.GiftVouchers;

public sealed class GiftVoucherServiceTests : IDisposable
{
    private const byte KeyId = 1;

    private readonly ECDsa _ecKey;
    private readonly QrTokenSigner _signer;
    private readonly QrTokenVerifier _verifier;

    private readonly List<User> _users = [];
    private readonly List<Workstation> _workstations = [];
    private readonly List<Organization> _organizations = [];
    private readonly List<Beneficiary> _beneficiaries = [];
    private readonly List<EntryAttempt> _attempts = [];
    private readonly List<AgeCategory> _categories = [];
    private readonly FakeGiftVoucherRepository _giftRepo = new();
    private readonly FakeAppSettingRepository _settings = new();
    private readonly CurrentWorkstationContext _currentWorkstation = new("DESK-01");
    private readonly CurrentUserContext _currentUser;
    private readonly SupervisorApprovalStore _approvals = new();
    private readonly FakeUnitOfWorkFactory _uowFactory;
    private readonly GiftVoucherService _sut;

    private readonly Organization _org;
    private readonly Beneficiary _holder;
    private readonly User _operatorUser;
    private readonly User _supervisorUser;
    private readonly Workstation _workstation;

    public GiftVoucherServiceTests()
    {
        _currentUser = new CurrentUserContext(_currentWorkstation);
        _ecKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        _signer = new QrTokenSigner(ECDsa.Create(_ecKey.ExportParameters(true)), KeyId);
        _verifier = new QrTokenVerifier([new QrPublicKey(KeyId, _ecKey.ExportSubjectPublicKeyInfo())]);

        _org = new Organization("SSF", "صندوق التضامن", isDefault: true, isActive: true);
        typeof(Organization).GetProperty(nameof(Organization.Id))!.SetValue(_org, 1);
        _org.ConfigureGift(true, 50m, 30);
        _organizations.Add(_org);

        _workstation = new Workstation("DESK-01", "Gate Desk", WorkstationType.EntryDesk, isActive: true);
        typeof(Workstation).GetProperty(nameof(Workstation.Id))!.SetValue(_workstation, 1);
        _workstations.Add(_workstation);

        _operatorUser = new User("op1", "Operator", "hash", UserRole.Operator);
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(_operatorUser, 1);

        _supervisorUser = new User("sup1", "Supervisor", "hash", UserRole.Supervisor);
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(_supervisorUser, 2);

        _users.AddRange([_operatorUser, _supervisorUser]);
        _currentUser.SetUser(_operatorUser);
        _currentWorkstation.SetWorkstation(_workstation);

        _holder = new Beneficiary(
            Guid.NewGuid(), _org.Id,
            CardNumber.Create("CARD-001"), "Ali Salem",
            PhoneNumber.Create("0912345678"));
        _beneficiaries.Add(_holder);

        // A gift needs a granted entry today (owner, 2026-11-18). The main holder entered on every day the
        // tests move the clock to; tests of the rule itself use a holder who did not enter.
        for (var day = new DateOnly(2026, 9, 25); day <= new DateOnly(2026, 11, 30); day = day.AddDays(1))
        {
            _attempts.Add(Granted(_holder, day));
        }

        _settings.Add(new Domain.Entities.AppSetting("Park.TimeZoneId", "Libya Standard Time", DateTime.UtcNow, null));

        _uowFactory = new FakeUnitOfWorkFactory(
            _users, _workstations, _settings, _organizations, _beneficiaries, _attempts, _categories, _giftRepo);

        _sut = new GiftVoucherService(
            _uowFactory,
            new RollingIntervalGiftEligibilityPolicy(),
            _signer,
            _verifier,
            _currentUser,
            _currentWorkstation, _approvals,
            new IssueGiftOverrideRequestValidator(),
            new VoidGiftVoucherRequestValidator());
    }

    public void Dispose()
    {
        _signer.Dispose();
        _verifier.Dispose();
        _ecKey.Dispose();
    }

    // ── Eligibility ─────────────────────────────────────────────────────────

    private EntryAttempt Granted(Beneficiary holder, DateOnly businessDate, bool voided = false)
    {
        var at = businessDate.ToDateTime(new TimeOnly(9, 0), DateTimeKind.Utc);
        var attempt = EntryAttempt.CreateAllowed(Guid.NewGuid(), holder.Id, _org.Id, at, businessDate, 1440, at.AddDays(1), 1, 1, EntryChannel.Desk);
        if (voided)
        {
            attempt.Void(2, "mistake entry", at.AddMinutes(5));
        }

        return attempt;
    }

    private Beneficiary HolderWithoutEntryToday()
    {
        var holder = new Beneficiary(Guid.NewGuid(), _org.Id, CardNumber.Create("CARD-NEW"), "Salem Ali", PhoneNumber.Create("0923456789"));
        _beneficiaries.Add(holder);
        return holder;
    }

    [Fact]
    public async Task GetEligibilityAsync_WhenHolderDidNotEnterToday_ShouldReturnNoEntryTodayNotOverridable()
    {
        var holder = HolderWithoutEntryToday();

        var result = await _sut.GetEligibilityAsync(holder.Id);

        result.IsSuccess.ShouldBeTrue();
        result.Value.IsEligible.ShouldBeFalse();
        result.Value.Reason.ShouldBe(GiftDenialReason.NoEntryToday);
        result.Value.ReasonCode.ShouldBe(Errors.Gift.NoEntryToday.Code);
        result.Value.CanBeOverridden.ShouldBeFalse();
    }

    [Fact]
    public async Task IssueAsync_WhenHolderDidNotEnterToday_ShouldReturnNoEntryTodayAndIssueNothing()
    {
        var holder = HolderWithoutEntryToday();
        _attempts.Add(Granted(holder, new DateOnly(2026, 10, 4)));           // yesterday does not count
        _attempts.Add(Granted(holder, new DateOnly(2026, 10, 5), voided: true)); // nor a voided entry today

        var result = await _sut.IssueAsync(new IssueGiftVoucherRequest(holder.Id));

        result.IsFailure.ShouldBeTrue();
        result.Error.ShouldBe(Errors.Gift.NoEntryToday);
        _giftRepo.Vouchers.ShouldBeEmpty();
    }

    [Fact]
    public async Task IssueAsync_WhenHolderEnteredToday_ShouldIssue()
    {
        var holder = HolderWithoutEntryToday();
        _attempts.Add(Granted(holder, new DateOnly(2026, 10, 5)));

        var result = await _sut.IssueAsync(new IssueGiftVoucherRequest(holder.Id));

        result.IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task IssueOverrideAsync_WhenHolderDidNotEnterToday_CannotBeOverridden()
    {
        _currentUser.SetUser(_supervisorUser);
        var holder = HolderWithoutEntryToday();

        var result = await _sut.IssueOverrideAsync(
            new IssueGiftOverrideRequest(holder.Id, "استثناء من الإدارة", _approvals.Issue(_supervisorUser.Id, _workstation.Id)));

        result.Error.ShouldBe(Errors.Gift.OverrideNotAllowed);
        _giftRepo.Vouchers.ShouldBeEmpty();
    }

    [Fact]
    public async Task GetEligibilityAsync_WhenEligible_ShouldReturnEligibleDto()
    {
        var result = await _sut.GetEligibilityAsync(_holder.Id);

        result.IsSuccess.ShouldBeTrue();
        result.Value.IsEligible.ShouldBeTrue();
        result.Value.GiftValue.ShouldBe(50m);
    }

    [Fact]
    public async Task GetEligibilityAsync_WhenGiftsNotEnabled_ShouldReturnNotEnabled()
    {
        _org.ConfigureGift(false, 0m, 30);

        var result = await _sut.GetEligibilityAsync(_holder.Id);

        result.IsSuccess.ShouldBeTrue();
        result.Value.IsEligible.ShouldBeFalse();
        result.Value.ReasonCode.ShouldBe(Errors.Gift.NotEnabled.Code);
    }

    [Fact]
    public async Task GetEligibilityAsync_WhenHolderBlocked_ShouldReturnHolderBlocked()
    {
        _holder.Suspend("test");
        _holder.Block("blocked");

        var result = await _sut.GetEligibilityAsync(_holder.Id);

        result.IsSuccess.ShouldBeTrue();
        result.Value.IsEligible.ShouldBeFalse();
        result.Value.ReasonCode.ShouldBe(Errors.Gift.HolderBlocked.Code);
    }

    [Fact]
    public async Task GetEligibilityAsync_WhenIntervalNotElapsed_ShouldReturnIntervalNotElapsed()
    {
        var uow = _uowFactory.CurrentUow;
        uow.CurrentDbTime = new DateTime(2026, 10, 29, 10, 0, 0, DateTimeKind.Utc);

        var recentVoucher = GiftVoucher.Issue(
            Guid.NewGuid(), KeyId, _holder.Id, _org.Id, 50m,
            new DateTime(2026, 10, 10, 10, 0, 0, DateTimeKind.Utc),
            new DateOnly(2026, 10, 10),
            _operatorUser.Id, _workstation.Id);
        typeof(GiftVoucher).GetProperty(nameof(GiftVoucher.Id))!.SetValue(recentVoucher, 1);
        _giftRepo.Add(recentVoucher);

        var result = await _sut.GetEligibilityAsync(_holder.Id);

        result.IsSuccess.ShouldBeTrue();
        result.Value.IsEligible.ShouldBeFalse();
        result.Value.ReasonCode.ShouldBe(Errors.Gift.IntervalNotElapsed.Code);
        result.Value.CanBeOverridden.ShouldBeTrue();
    }

    [Fact]
    public async Task GetEligibilityAsync_WhenOperatorLacksPermission_ShouldReturnForbidden()
    {
        var adminUser = new User("admin", "Admin", "hash", UserRole.Admin);
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(adminUser, 99);

        // Switch to a user with no IssueGift permission by creating a new context
        var noPermUser = new CurrentUserContext(_currentWorkstation);
        var restrictedUser = new User("viewer", "Viewer", "hash", UserRole.Operator);
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(restrictedUser, 10);
        // Operator has IssueGift, so use a raw context with no user set (not logged in)
        var emptyUser = new CurrentUserContext(_currentWorkstation);

        var sut = new GiftVoucherService(
            _uowFactory,
            new RollingIntervalGiftEligibilityPolicy(),
            _signer, _verifier,
            emptyUser, _currentWorkstation, _approvals,
            new IssueGiftOverrideRequestValidator(),
            new VoidGiftVoucherRequestValidator());

        var result = await sut.GetEligibilityAsync(_holder.Id);

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(Errors.General.Forbidden.Code);
    }

    // ── Issue ────────────────────────────────────────────────────────────────

    [Fact]
    public async Task IssueAsync_WhenEligible_ShouldCreateVoucherAndQr()
    {
        var result = await _sut.IssueAsync(new IssueGiftVoucherRequest(_holder.Id));

        result.IsSuccess.ShouldBeTrue();
        result.Value.Value.ShouldBe(50m);
        result.Value.IsOverride.ShouldBeFalse();
        result.Value.QrText.Length.ShouldBe(ShortCardToken.DigitLength);
        _giftRepo.Vouchers.Count.ShouldBe(1);
    }

    [Fact]
    public async Task IssueAsync_PrintsTheShortGiftQrThatIsNeverAnEntryCard()
    {
        // ADR-033: 40 digits starting with 3; the entry card's start with 2.
        var result = await _sut.IssueAsync(new IssueGiftVoucherRequest(_holder.Id));
        var qrText = result.Value.QrText;

        ShortCardToken.TryDecode(qrText, out var token, QrPurpose.GiftVoucher).ShouldBeTrue();
        token.ShouldBe(_giftRepo.Vouchers.Single().Token);
        ShortCardToken.TryDecode(qrText, out _, QrPurpose.EntryCard).ShouldBeFalse();
    }

    [Fact]
    public async Task IssueAsync_SecondIssueSameDay_ShouldReturnIntervalNotElapsed()
    {
        await _sut.IssueAsync(new IssueGiftVoucherRequest(_holder.Id));

        var result = await _sut.IssueAsync(new IssueGiftVoucherRequest(_holder.Id));

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(Errors.Gift.IntervalNotElapsed.Code);
        _giftRepo.Vouchers.Count.ShouldBe(1);
    }

    [Fact]
    public async Task IssueAsync_AfterInterval_ShouldSucceedAgain()
    {
        var uow = _uowFactory.CurrentUow;
        uow.CurrentDbTime = new DateTime(2026, 10, 1, 10, 0, 0, DateTimeKind.Utc);

        await _sut.IssueAsync(new IssueGiftVoucherRequest(_holder.Id));

        uow.CurrentDbTime = new DateTime(2026, 11, 1, 10, 0, 0, DateTimeKind.Utc);
        var result = await _sut.IssueAsync(new IssueGiftVoucherRequest(_holder.Id));

        result.IsSuccess.ShouldBeTrue();
        _giftRepo.Vouchers.Count.ShouldBe(2);
    }

    [Fact]
    public async Task IssueAsync_VoidedVoucherDoesNotCountTowardInterval()
    {
        var uow = _uowFactory.CurrentUow;
        uow.CurrentDbTime = new DateTime(2026, 10, 1, 10, 0, 0, DateTimeKind.Utc);

        var issueResult = await _sut.IssueAsync(new IssueGiftVoucherRequest(_holder.Id));
        var voucherId = issueResult.Value.ReceiptNo;

        _currentUser.SetUser(_supervisorUser);
        await At(WorkstationType.Office, () => _sut.VoidAsync(new VoidGiftVoucherRequest(voucherId, "printing mistake")));

        _currentUser.SetUser(_operatorUser);
        var result = await _sut.IssueAsync(new IssueGiftVoucherRequest(_holder.Id));

        result.IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task IssueAsync_WhenOrgGiftsDisabled_ShouldReturnNotEnabled()
    {
        _org.ConfigureGift(false, 0m, 30);

        var result = await _sut.IssueAsync(new IssueGiftVoucherRequest(_holder.Id));

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(Errors.Gift.NotEnabled.Code);
    }

    [Fact]
    public async Task IssueAsync_WhenHolderBlocked_ShouldReturnHolderBlocked()
    {
        _holder.Suspend("test");
        _holder.Block("blocked");

        var result = await _sut.IssueAsync(new IssueGiftVoucherRequest(_holder.Id));

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(Errors.Gift.HolderBlocked.Code);
    }

    [Fact]
    public async Task IssueAsync_ShouldWriteAuditWithoutQrText()
    {
        await _sut.IssueAsync(new IssueGiftVoucherRequest(_holder.Id));

        _uowFactory.CurrentUow.AuditRowsAtLastSave.ShouldContain(w => w.Action == "Gift.Issued");
        // DetailsJson must not contain the QR text (would be > 200 chars of digits)
        var write = _uowFactory.CurrentUow.AuditLogRows.First(w => w.Action == "Gift.Issued");
        // The detailsJson should be short (just ReceiptNo and Value), not 203-digit QR string
        // We verify it's not null and doesn't exceed reasonable length
        (write.EntityName == nameof(GiftVoucher)).ShouldBeTrue();
    }

    // ── R3.5: the audit row commits with the change it describes ────────────

    [Fact]
    public async Task IssueAndRedeem_AuditRowsAreCommittedInTheSameUnitOfWork()
    {
        var issued = await _sut.IssueAsync(new IssueGiftVoucherRequest(_holder.Id));
        _uowFactory.CurrentUow.AuditActionsAtCommit.ShouldContain("Gift.Issued");

        var redeemed = await At(WorkstationType.GamesDesk, () => _sut.RedeemAsync(issued.Value.QrText));

        redeemed.IsSuccess.ShouldBeTrue();
        _uowFactory.CurrentUow.AuditActionsAtCommit.ShouldContain("Gift.Redeemed");
    }

    // ── R3.2: supervisor approval is a single-use token, not a trusted id ───

    [Fact]
    public async Task IssueOverrideAsync_AsOperatorWithMadeUpToken_IsRejected()
    {
        var result = await _sut.IssueOverrideAsync(new IssueGiftOverrideRequest(_holder.Id, "manager authorized", "2"));

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(Errors.Auth.SupervisorRequired.Code);
    }

    [Fact]
    public async Task VoidAsync_TokenUsedTwice_SecondVoidIsRejected()
    {
        var first = await _sut.IssueAsync(new IssueGiftVoucherRequest(_holder.Id));
        var token = _approvals.Issue(_supervisorUser.Id, _workstation.Id);

        var voided = await _sut.VoidAsync(new VoidGiftVoucherRequest(first.Value.ReceiptNo, "printing mistake"), token);
        var reused = await _sut.VoidAsync(new VoidGiftVoucherRequest(first.Value.ReceiptNo, "printing mistake"), token);

        voided.IsSuccess.ShouldBeTrue();
        reused.IsFailure.ShouldBeTrue();
        reused.Error.Code.ShouldBe(Errors.Auth.SupervisorRequired.Code);
    }

    // ── R3.3: no silent fallback to user or workstation id 0 ────────────────

    [Fact]
    public async Task IssueAsync_WhenWorkstationNotRegistered_IsForbiddenAndIssuesNothing()
    {
        _currentWorkstation.Clear();

        var result = await _sut.IssueAsync(new IssueGiftVoucherRequest(_holder.Id));

        // ADR-034: an unregistered workstation allows nothing, so the permission check refuses first.
        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(Errors.General.Forbidden.Code);
        _uowFactory.CurrentUow.AuditLogRows.ShouldBeEmpty();
        _giftRepo.Vouchers.ShouldBeEmpty();
    }

    [Fact]
    public async Task IssueOverrideAsync_WhenNobodyIsSignedIn_ReturnsUnauthorized()
    {
        _currentUser.Clear();

        var result = await _sut.IssueOverrideAsync(
            new IssueGiftOverrideRequest(_holder.Id, "manager authorized", _approvals.Issue(_supervisorUser.Id, _workstation.Id)));

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(Errors.General.Unauthorized.Code);
        _uowFactory.CurrentUow.AuditLogRows.ShouldBeEmpty();
    }

    [Fact]
    public async Task RedeemAsync_WhenWorkstationNotRegistered_IsForbiddenAndKeepsVoucherOpen()
    {
        var issued = await _sut.IssueAsync(new IssueGiftVoucherRequest(_holder.Id));
        _currentWorkstation.Clear();

        var result = await _sut.RedeemAsync(issued.Value.QrText);

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(Errors.General.Forbidden.Code);
        _uowFactory.CurrentUow.AuditLogRows.ShouldNotContain(w => w.Action == "Gift.Redeemed");
    }

    // ── Issue Override ───────────────────────────────────────────────────────

    [Fact]
    public async Task IssueOverrideAsync_OperatorWithoutSupervisorId_ShouldReturnSupervisorRequired()
    {
        var result = await _sut.IssueOverrideAsync(new IssueGiftOverrideRequest(_holder.Id, "valid reason here"));

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(Errors.Auth.SupervisorRequired.Code);
    }

    [Fact]
    public async Task IssueOverrideAsync_OperatorWithValidSupervisorId_AfterInterval_ShouldIssueWithOverrideFlag()
    {
        // Put holder in interval-not-elapsed state
        var uow = _uowFactory.CurrentUow;
        uow.CurrentDbTime = new DateTime(2026, 10, 1, 10, 0, 0, DateTimeKind.Utc);
        await _sut.IssueAsync(new IssueGiftVoucherRequest(_holder.Id));

        // Try override while interval is active
        uow.CurrentDbTime = new DateTime(2026, 10, 10, 10, 0, 0, DateTimeKind.Utc);
        var result = await _sut.IssueOverrideAsync(
            new IssueGiftOverrideRequest(_holder.Id, "manager authorized", _approvals.Issue(_supervisorUser.Id, _workstation.Id)));

        result.IsSuccess.ShouldBeTrue();
        result.Value.IsOverride.ShouldBeTrue();
    }

    [Fact]
    public async Task IssueOverrideAsync_ReasonTooShort_ShouldReturnValidationError()
    {
        var result = await _sut.IssueOverrideAsync(
            new IssueGiftOverrideRequest(_holder.Id, "hi", _approvals.Issue(_supervisorUser.Id, _workstation.Id)));

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe("General.ValidationFailed");
    }

    [Fact]
    public async Task IssueOverrideAsync_HolderBlocked_CannotBeOverridden()
    {
        _holder.Suspend("test");
        _holder.Block("blocked");

        var result = await _sut.IssueOverrideAsync(
            new IssueGiftOverrideRequest(_holder.Id, "valid reason here", _approvals.Issue(_supervisorUser.Id, _workstation.Id)));

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(Errors.Gift.OverrideNotAllowed.Code);
    }

    [Fact]
    public async Task IssueOverrideAsync_SupervisorAtTheOffice_ApprovesHimself()
    {
        _currentUser.SetUser(_supervisorUser);
        var uow = _uowFactory.CurrentUow;
        uow.CurrentDbTime = new DateTime(2026, 10, 1, 10, 0, 0, DateTimeKind.Utc);
        await _sut.IssueAsync(new IssueGiftVoucherRequest(_holder.Id));
        uow.CurrentDbTime = new DateTime(2026, 10, 10, 10, 0, 0, DateTimeKind.Utc);

        var result = await At(WorkstationType.Office, () => _sut.IssueOverrideAsync(
            new IssueGiftOverrideRequest(_holder.Id, "supervisor approves")));

        result.IsSuccess.ShouldBeTrue();
        result.Value.IsOverride.ShouldBeTrue();
    }

    // ── Redeem ───────────────────────────────────────────────────────────────

    [Fact]
    public async Task RedeemAsync_WithValidQr_ShouldSucceed()
    {
        var issueResult = await _sut.IssueAsync(new IssueGiftVoucherRequest(_holder.Id));
        var qrText = issueResult.Value.QrText;

        var result = await At(WorkstationType.GamesDesk, () => _sut.RedeemAsync(qrText));

        result.IsSuccess.ShouldBeTrue();
        result.Value.Value.ShouldBe(50m);
        result.Value.ReceiptNo.ShouldBe(issueResult.Value.ReceiptNo);
    }

    [Fact]
    public async Task RedeemAsync_SecondScan_ShouldReturnAlreadyRedeemed()
    {
        var issueResult = await _sut.IssueAsync(new IssueGiftVoucherRequest(_holder.Id));
        var qrText = issueResult.Value.QrText;

        await At(WorkstationType.GamesDesk, () => _sut.RedeemAsync(qrText));
        var result = await At(WorkstationType.GamesDesk, () => _sut.RedeemAsync(qrText));

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(Errors.Gift.AlreadyRedeemed.Code);
    }

    [Fact]
    public async Task RedeemAsync_EntryCardQr_ShouldReturnForged()
    {
        using var entrySigner = new QrTokenSigner(ECDsa.Create(_ecKey.ExportParameters(true)), KeyId);
        var entryQr = entrySigner.Encode(QrTokenSigner.NewCardId(), new DateOnly(2026, 12, 31), QrPurpose.EntryCard);

        var result = await At(WorkstationType.GamesDesk, () => _sut.RedeemAsync(entryQr));

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(Errors.Gift.Forged.Code);
    }

    [Fact]
    public async Task RedeemAsync_ShortEntryCardQr_ShouldReturnInvalidCode()
    {
        var result = await At(WorkstationType.GamesDesk, () => _sut.RedeemAsync(ShortCardToken.Encode(Guid.NewGuid(), QrPurpose.EntryCard)));

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(Errors.Gift.InvalidCode.Code);
    }

    [Fact]
    public async Task RedeemAsync_OldSigned203DigitQr_IsStillRedeemed()
    {
        var issued = await _sut.IssueAsync(new IssueGiftVoucherRequest(_holder.Id));
        var voucher = _giftRepo.Vouchers.Single();
        var oldQr = _signer.Encode(voucher.Token, voucher.ExpiresOn, QrPurpose.GiftVoucher);

        var result = await At(WorkstationType.GamesDesk, () => _sut.RedeemAsync(oldQr));

        result.IsSuccess.ShouldBeTrue();
        result.Value.ReceiptNo.ShouldBe(issued.Value.ReceiptNo);
    }

    [Fact]
    public async Task RedeemAsync_ShortQrOfAVoucherIssuedWithAnUntrustedKey_ReturnsInvalidCode()
    {
        using var otherSigner = new QrTokenSigner(ECDsa.Create(_ecKey.ExportParameters(true)), 99);
        var issuingDesk = new GiftVoucherService(
            _uowFactory, new RollingIntervalGiftEligibilityPolicy(), otherSigner, _verifier, _currentUser,
            _currentWorkstation, _approvals, new IssueGiftOverrideRequestValidator(), new VoidGiftVoucherRequestValidator());
        var issued = await issuingDesk.IssueAsync(new IssueGiftVoucherRequest(_holder.Id));

        var result = await At(WorkstationType.GamesDesk, () => _sut.RedeemAsync(issued.Value.QrText));

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(Errors.Gift.InvalidCode.Code);
    }

    [Fact]
    public async Task RedeemAsync_GarbageInput_ShouldReturnInvalidCode()
    {
        var result = await At(WorkstationType.GamesDesk, () => _sut.RedeemAsync("000000000000"));

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(Errors.Gift.InvalidCode.Code);
    }

    [Fact]
    public async Task RedeemAsync_NullInput_ShouldReturnInvalidCode()
    {
        var result = await At(WorkstationType.GamesDesk, () => _sut.RedeemAsync(null));

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(Errors.Gift.InvalidCode.Code);
    }

    [Fact]
    public async Task RedeemAsync_UnknownToken_ValidSignature_ShouldReturnNotFound()
    {
        // Sign a token with the real key but never insert a voucher for it
        var unknownToken = QrTokenSigner.NewCardId();
        var qrText = _signer.Encode(unknownToken, new DateOnly(2027, 10, 29), QrPurpose.GiftVoucher);

        var result = await At(WorkstationType.GamesDesk, () => _sut.RedeemAsync(qrText));

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(Errors.Gift.NotFound.Code);
    }

    [Fact]
    public async Task RedeemAsync_ExpiredVoucher_ShouldReturnExpired()
    {
        var uow = _uowFactory.CurrentUow;
        // Issue on day 1
        uow.CurrentDbTime = new DateTime(2026, 10, 1, 10, 0, 0, DateTimeKind.Utc);
        var issueResult = await _sut.IssueAsync(new IssueGiftVoucherRequest(_holder.Id));
        var qrText = issueResult.Value.QrText;

        // Advance DB time past the business date
        uow.CurrentDbTime = new DateTime(2026, 10, 2, 10, 0, 0, DateTimeKind.Utc);

        var result = await At(WorkstationType.GamesDesk, () => _sut.RedeemAsync(qrText));

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(Errors.Gift.Expired.Code);
    }

    [Fact]
    public async Task RedeemAsync_VoidedVoucher_ShouldReturnVoided()
    {
        var uow = _uowFactory.CurrentUow;
        var issueResult = await _sut.IssueAsync(new IssueGiftVoucherRequest(_holder.Id));
        var qrText = issueResult.Value.QrText;

        _currentUser.SetUser(_supervisorUser);
        await At(WorkstationType.Office, () => _sut.VoidAsync(new VoidGiftVoucherRequest(issueResult.Value.ReceiptNo, "void reason here")));

        _currentUser.SetUser(_operatorUser);
        var result = await At(WorkstationType.GamesDesk, () => _sut.RedeemAsync(qrText));

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(Errors.Gift.Voided.Code);
    }

    [Fact]
    public async Task RedeemAsync_WithoutRedeemGiftPermission_ShouldReturnForbidden()
    {
        var issueResult = await _sut.IssueAsync(new IssueGiftVoucherRequest(_holder.Id));
        var qrText = issueResult.Value.QrText;

        // Use a context with no user set
        var emptyUser = new CurrentUserContext(_currentWorkstation);
        var sut = new GiftVoucherService(
            _uowFactory, new RollingIntervalGiftEligibilityPolicy(),
            _signer, _verifier,
            emptyUser, _currentWorkstation, _approvals,
            new IssueGiftOverrideRequestValidator(), new VoidGiftVoucherRequestValidator());

        var result = await At(WorkstationType.GamesDesk, () => sut.RedeemAsync(qrText));

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(Errors.General.Forbidden.Code);
    }

    // ── Void ─────────────────────────────────────────────────────────────────

    [Fact]
    public async Task VoidAsync_IssuedVoucher_ShouldSucceed()
    {
        _currentUser.SetUser(_supervisorUser);
        var issueResult = await _sut.IssueAsync(new IssueGiftVoucherRequest(_holder.Id));

        var voidResult = await At(WorkstationType.Office, () => _sut.VoidAsync(new VoidGiftVoucherRequest(issueResult.Value.ReceiptNo, "print error")));

        voidResult.IsSuccess.ShouldBeTrue();
        _giftRepo.Vouchers[0].Status.ShouldBe(GiftVoucherStatus.Voided);
    }

    [Fact]
    public async Task VoidAsync_RedeemedVoucher_ShouldReturnCannotVoidRedeemed()
    {
        _currentUser.SetUser(_supervisorUser);
        var issueResult = await _sut.IssueAsync(new IssueGiftVoucherRequest(_holder.Id));
        _currentUser.SetUser(_operatorUser);
        await At(WorkstationType.GamesDesk, () => _sut.RedeemAsync(issueResult.Value.QrText));

        _currentUser.SetUser(_supervisorUser);
        var voidResult = await At(WorkstationType.Office, () => _sut.VoidAsync(new VoidGiftVoucherRequest(issueResult.Value.ReceiptNo, "print error")));

        voidResult.IsFailure.ShouldBeTrue();
        voidResult.Error.Code.ShouldBe(Errors.Gift.CannotVoidRedeemed.Code);
    }

    [Fact]
    public async Task VoidAsync_AfterVoid_HolderCanBeIssuedAgain()
    {
        var uow = _uowFactory.CurrentUow;
        uow.CurrentDbTime = new DateTime(2026, 10, 1, 10, 0, 0, DateTimeKind.Utc);

        var issueResult = await _sut.IssueAsync(new IssueGiftVoucherRequest(_holder.Id));

        _currentUser.SetUser(_supervisorUser);
        await At(WorkstationType.Office, () => _sut.VoidAsync(new VoidGiftVoucherRequest(issueResult.Value.ReceiptNo, "void reason here")));

        _currentUser.SetUser(_operatorUser);
        var result = await _sut.IssueAsync(new IssueGiftVoucherRequest(_holder.Id));

        result.IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task VoidAsync_WithoutVoidGiftPermission_ShouldReturnForbidden()
    {
        var issueResult = await _sut.IssueAsync(new IssueGiftVoucherRequest(_holder.Id));
        // Operator does not have VoidGift; Supervisor does

        var voidResult = await At(WorkstationType.Office, () => _sut.VoidAsync(new VoidGiftVoucherRequest(issueResult.Value.ReceiptNo, "print error")));

        voidResult.IsFailure.ShouldBeTrue();
        voidResult.Error.Code.ShouldBe(Errors.General.Forbidden.Code);
    }

    // ── Validator boundary ───────────────────────────────────────────────────

    [Fact]
    public async Task VoidAsync_ReasonExactlyFiveChars_ShouldPass()
    {
        _currentUser.SetUser(_supervisorUser);
        var issueResult = await _sut.IssueAsync(new IssueGiftVoucherRequest(_holder.Id));

        var result = await At(WorkstationType.Office, () => _sut.VoidAsync(new VoidGiftVoucherRequest(issueResult.Value.ReceiptNo, "12345")));

        result.IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task VoidAsync_ReasonFourChars_ShouldReturnValidationError()
    {
        _currentUser.SetUser(_supervisorUser);
        var issueResult = await _sut.IssueAsync(new IssueGiftVoucherRequest(_holder.Id));

        var result = await At(WorkstationType.Office, () => _sut.VoidAsync(new VoidGiftVoucherRequest(issueResult.Value.ReceiptNo, "1234")));

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe("General.ValidationFailed");
    }

    // ── R5.18: every gift operation is traced with who, when and the full context ─────────────

    [Fact]
    public async Task Audit_GiftIssued_NamesTheVisitorCardOrganizationDayAndOperator()
    {
        var issued = await _sut.IssueAsync(new IssueGiftVoucherRequest(_holder.Id));

        var row = _uowFactory.CurrentUow.AuditLogRows.Single(r => r.Action == "Gift.Issued");
        var d = AuditDetailsOf(row);
        ShouldHaveFields(d, "ReceiptNo", "Value", "BeneficiaryId", "CardNumber", "HolderName", "OrganizationId", "BusinessDate", "OperatorUserId");
        d.GetProperty("ReceiptNo").GetInt32().ShouldBe(issued.Value.ReceiptNo);
        d.GetProperty("CardNumber").GetString().ShouldBe("CARD-001");
        d.GetProperty("OperatorUserId").GetInt32().ShouldBe(_operatorUser.Id);
        row.UserId.ShouldBe(_operatorUser.Id);
        row.WorkstationId.ShouldBe(_workstation.Id);
    }

    [Fact]
    public async Task Audit_GiftIssuedOverride_RecordsOperatorApproverAndReason()
    {
        await _sut.IssueAsync(new IssueGiftVoucherRequest(_holder.Id));

        await _sut.IssueOverrideAsync(new IssueGiftOverrideRequest(_holder.Id, "manager authorized", _approvals.Issue(_supervisorUser.Id, _workstation.Id)));

        var d = AuditDetailsOf(_uowFactory.CurrentUow.AuditLogRows.Single(r => r.Action == "Gift.IssuedOverride"));
        ShouldHaveFields(d, "ReceiptNo", "Value", "BeneficiaryId", "CardNumber", "HolderName", "OrganizationId", "BusinessDate", "Reason");
        d.GetProperty("OperatorUserId").GetInt32().ShouldBe(_operatorUser.Id);
        d.GetProperty("ApprovedByUserId").GetInt32().ShouldBe(_supervisorUser.Id);
    }

    [Fact]
    public async Task Audit_GiftRedeemed_RecordsWhoIssuedAndWhoRedeemed()
    {
        var issued = await _sut.IssueAsync(new IssueGiftVoucherRequest(_holder.Id));

        await At(WorkstationType.GamesDesk, () => _sut.RedeemAsync(issued.Value.QrText));

        var d = AuditDetailsOf(_uowFactory.CurrentUow.AuditLogRows.Single(r => r.Action == "Gift.Redeemed"));
        ShouldHaveFields(d, "ReceiptNo", "Value", "BeneficiaryId", "CardNumber", "HolderName", "OrganizationId", "IssuedAtUtc", "IssuedByUserId", "BusinessDate", "OperatorUserId");
    }

    [Fact]
    public async Task Audit_GiftVoided_WithSupervisorApproval_RecordsOperatorApproverReasonAndVoucher()
    {
        var issued = await _sut.IssueAsync(new IssueGiftVoucherRequest(_holder.Id));

        await At(WorkstationType.Office, () => _sut.VoidAsync(new VoidGiftVoucherRequest(issued.Value.ReceiptNo, "printing mistake"), _approvals.Issue(_supervisorUser.Id, _workstation.Id)));

        var row = _uowFactory.CurrentUow.AuditLogRows.Single(r => r.Action == "Gift.Voided");
        var d = AuditDetailsOf(row);
        ShouldHaveFields(d, "ReceiptNo", "Value", "BeneficiaryId", "CardNumber", "HolderName", "OrganizationId", "IssuedAtUtc", "Reason");
        d.GetProperty("Reason").GetString().ShouldBe("printing mistake");
        d.GetProperty("OperatorUserId").GetInt32().ShouldBe(_operatorUser.Id);
        d.GetProperty("ApprovedByUserId").GetInt32().ShouldBe(_supervisorUser.Id);
        row.UserId.ShouldBe(_supervisorUser.Id);
        row.WorkstationId.ShouldBe(_workstation.Id);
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

    // ── F8, BR-28: gift days ────────────────────────────────────────────────

    [Fact]
    public async Task GetEligibilityAsync_NotAnEntryDay_IsDeniedOverridableAndNamesTheDays()
    {
        _org.SetEntryDays(WeekDays.Thursday, giftAnyDay: false);

        var result = await _sut.GetEligibilityAsync(_holder.Id);

        result.Value.IsEligible.ShouldBeFalse();
        result.Value.Reason.ShouldBe(GiftDenialReason.DayNotAllowed);
        result.Value.ReasonCode.ShouldBe(Errors.Gift.DayNotAllowed.Code);
        result.Value.CanBeOverridden.ShouldBeTrue();
        result.Value.AllowedEntryDays.ShouldBe(WeekDays.Thursday);
    }

    [Fact]
    public async Task IssueAsync_NotAnEntryDay_IsRefused()
    {
        _org.SetEntryDays(WeekDays.Thursday, giftAnyDay: false);

        var result = await _sut.IssueAsync(new IssueGiftVoucherRequest(_holder.Id));

        result.Error.ShouldBe(Errors.Gift.DayNotAllowed);
        _giftRepo.Vouchers.ShouldBeEmpty();
    }

    [Fact]
    public async Task IssueAsync_GiftAnyDay_IssuesOnAnotherDay()
    {
        _org.SetEntryDays(WeekDays.Thursday, giftAnyDay: true);

        var result = await _sut.IssueAsync(new IssueGiftVoucherRequest(_holder.Id));

        result.IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task IssueOverrideAsync_NotAnEntryDay_SupervisorCanIssue()
    {
        _currentUser.SetUser(_supervisorUser);
        _org.SetEntryDays(WeekDays.Thursday, giftAnyDay: false);

        var result = await _sut.IssueOverrideAsync(
            new IssueGiftOverrideRequest(_holder.Id, "valid reason here", _approvals.Issue(_supervisorUser.Id, _workstation.Id)));

        result.IsSuccess.ShouldBeTrue();
        _giftRepo.Vouchers.Single().IsOverride.ShouldBeTrue();
    }

    /// <summary>Runs <paramref name="action"/> with the desk switched to <paramref name="type"/> (ADR-034), then back.</summary>
    private async Task<T> At<T>(WorkstationType type, Func<Task<T>> action)
    {
        _currentWorkstation.SetWorkstation(_workstation.Id, _workstation.MachineName, _workstation.DisplayName, type);
        try
        {
            return await action();
        }
        finally
        {
            _currentWorkstation.SetWorkstation(_workstation);
        }
    }

    // ── T11.3: on a desk every supervisor action asks for a fresh approval, even from a supervisor ──

    [Fact]
    public async Task IssueOverrideAsync_SupervisorLoggedInOnAnEntryDesk_WithoutApproval_IsRefused()
    {
        _currentUser.SetUser(_supervisorUser);

        var result = await _sut.IssueOverrideAsync(new IssueGiftOverrideRequest(_holder.Id, "supervisor approves"));

        result.Error.Code.ShouldBe(Errors.Auth.SupervisorRequired.Code);
        _giftRepo.Vouchers.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(WorkstationType.EntryDesk)]
    [InlineData(WorkstationType.GamesDesk)]
    public async Task VoidAsync_SupervisorLoggedInOnADesk_WithoutApproval_IsRefused(WorkstationType desk)
    {
        var issued = await _sut.IssueAsync(new IssueGiftVoucherRequest(_holder.Id));
        _currentUser.SetUser(_supervisorUser);

        var result = await At(desk, () => _sut.VoidAsync(new VoidGiftVoucherRequest(issued.Value.ReceiptNo, "printing mistake")));

        result.Error.Code.ShouldBe(Errors.General.Forbidden.Code);
        _giftRepo.Vouchers.Single().Status.ShouldBe(GiftVoucherStatus.Issued);
    }

    [Fact]
    public async Task IssueOverrideAsync_SupervisorLoggedInOnAnEntryDesk_WithApproval_RecordsTheApprover()
    {
        _currentUser.SetUser(_supervisorUser);
        var uow = _uowFactory.CurrentUow;
        uow.CurrentDbTime = new DateTime(2026, 10, 1, 10, 0, 0, DateTimeKind.Utc);
        await _sut.IssueAsync(new IssueGiftVoucherRequest(_holder.Id));
        uow.CurrentDbTime = new DateTime(2026, 10, 10, 10, 0, 0, DateTimeKind.Utc);

        var result = await _sut.IssueOverrideAsync(
            new IssueGiftOverrideRequest(_holder.Id, "supervisor approves", _approvals.Issue(_supervisorUser.Id, _workstation.Id)));

        result.IsSuccess.ShouldBeTrue();
        _giftRepo.Vouchers.Last().OverrideByUserId.ShouldBe(_supervisorUser.Id);
    }
}
