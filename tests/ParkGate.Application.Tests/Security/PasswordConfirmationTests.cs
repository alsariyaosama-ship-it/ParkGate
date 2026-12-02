using ParkGate.Application.Auth.Services;
using ParkGate.Application.Auth.Validators;
using ParkGate.Application.Common;
using ParkGate.Application.Security;
using ParkGate.Application.Tests.Common;
using ParkGate.Domain.Entities;
using ParkGate.Domain.Enums;

namespace ParkGate.Application.Tests.Security;

/// <summary>T11.7 (ADR-034 rule 4): sensitive office changes need the user's own password again.</summary>
public sealed class PasswordConfirmationTests
{
    private readonly List<User> _users = [];
    private readonly FakePasswordHasher _hasher = new();
    private readonly CurrentWorkstationContext _workstation = TestSessions.Workstation(WorkstationType.Office, "OFFICE-1");
    private readonly CurrentUserContext _user;
    private readonly ManualTimeProvider _clock = new(new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero));
    private readonly PasswordConfirmationStore _store;
    private readonly AuthService _sut;
    private readonly User _admin;

    public PasswordConfirmationTests()
    {
        _user = new CurrentUserContext(_workstation);
        _store = new PasswordConfirmationStore(_clock);
        _admin = new User("admin", "Admin", _hasher.HashPassword("StrongPass123"), UserRole.Admin);
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(_admin, 1);
        _users.Add(_admin);
        _user.SetUser(_admin);

        _sut = new AuthService(
            new FakeUnitOfWorkFactory(_users, [], new FakeAppSettingRepository()), _hasher, _user, _workstation,
            new FirstRunAdminRequestValidator(), new LoginRequestValidator(), new ChangePasswordRequestValidator(),
            new SupervisorApprovalStore(), _store);
    }

    [Fact]
    public async Task ConfirmCurrentUserAsync_RightPassword_IssuesATokenForThisUserOnce()
    {
        var result = await _sut.ConfirmCurrentUserAsync("StrongPass123");

        result.IsSuccess.ShouldBeTrue();
        _store.TryConsume(result.Value, _user, _workstation).ShouldBeTrue();
        _store.TryConsume(result.Value, _user, _workstation).ShouldBeFalse();
    }

    [Theory]
    [InlineData("wrong")]
    [InlineData("")]
    public async Task ConfirmCurrentUserAsync_WrongPassword_IssuesNothing(string password)
    {
        var result = await _sut.ConfirmCurrentUserAsync(password);

        result.Error.ShouldBe(Errors.Auth.InvalidCredentials);
    }

    [Fact]
    public async Task ConfirmCurrentUserAsync_NobodySignedIn_IsUnauthorized()
    {
        _user.Clear();

        var result = await _sut.ConfirmCurrentUserAsync("StrongPass123");

        result.Error.ShouldBe(Errors.General.Unauthorized);
    }

    [Fact]
    public async Task Token_OfAnotherUser_IsRefused()
    {
        var token = (await _sut.ConfirmCurrentUserAsync("StrongPass123")).Value;
        _user.SetUser(2, "other", "Other", UserRole.Admin);

        _store.TryConsume(token, _user, _workstation).ShouldBeFalse();
    }

    [Fact]
    public async Task Token_OnAnotherWorkstation_IsRefused()
    {
        var token = (await _sut.ConfirmCurrentUserAsync("StrongPass123")).Value;
        var elsewhere = TestSessions.Workstation(WorkstationType.Office, "OFFICE-2");
        elsewhere.SetWorkstation(9, "OFFICE-2", "OFFICE-2", WorkstationType.Office);

        _store.TryConsume(token, _user, elsewhere).ShouldBeFalse();
    }

    [Fact]
    public async Task Token_AfterTwoMinutes_IsRefused()
    {
        var token = (await _sut.ConfirmCurrentUserAsync("StrongPass123")).Value;
        _clock.Now = _clock.Now.AddMinutes(2).AddSeconds(1);

        _store.TryConsume(token, _user, _workstation).ShouldBeFalse();
    }
}
