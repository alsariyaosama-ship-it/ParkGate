using FluentValidation;
using ParkGate.Application.Common;
using ParkGate.Application.Ports.Persistence;
using ParkGate.Application.Ports.Security;
using ParkGate.Application.Security;
using ParkGate.Application.Users.DTOs;
using ParkGate.Domain.Entities;
using ParkGate.Domain.Enums;

namespace ParkGate.Application.Users.Services;

public sealed class UserService : IUserService
{
    private readonly IUnitOfWorkFactory _uowFactory;
    private readonly IPasswordHasher _passwordHasher;
    private readonly ICurrentUser _currentUser;
    private readonly ICurrentWorkstation _currentWorkstation;
    private readonly IValidator<CreateUserRequest> _createValidator;
    private readonly PasswordConfirmationStore _confirmations;

    public UserService(
        IUnitOfWorkFactory uowFactory,
        IPasswordHasher passwordHasher,
        ICurrentUser currentUser,
        ICurrentWorkstation currentWorkstation,
        IValidator<CreateUserRequest> createValidator,
        PasswordConfirmationStore confirmations)
    {
        _confirmations = confirmations;
        _uowFactory = uowFactory;
        _passwordHasher = passwordHasher;
        _currentUser = currentUser;
        _currentWorkstation = currentWorkstation;
        _createValidator = createValidator;
    }

    public async Task<IReadOnlyList<UserDto>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await using var uow = _uowFactory.Create();
        var users = await uow.Users.GetAllAsync(cancellationToken);
        return users.Select(u => u.ToDto()).ToList();
    }

    public async Task<Result<UserDto>> GetByIdAsync(int id, CancellationToken cancellationToken = default)
    {
        await using var uow = _uowFactory.Create();
        var user = await uow.Users.GetByIdAsync(id, cancellationToken);
        if (user is null)
        {
            return Errors.User.NotFound;
        }

        return user.ToDto();
    }

    public async Task<Result<UserDto>> CreateAsync(CreateUserRequest request, string? confirmationToken = null, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.Has(Permission.ManageUsers))
        {
            return Errors.General.Forbidden;
        }

        var validation = await _createValidator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            return validation.ToError();
        }

        // ADR-034 rule 4: the user typed their own password again just now.
        if (!_confirmations.TryConsume(confirmationToken, _currentUser, _currentWorkstation))
        {
            return Errors.Auth.PasswordConfirmationRequired;
        }

        await using var uow = _uowFactory.Create();
        var normalizedUserName = request.UserName.Trim().ToLowerInvariant();
        var existing = await uow.Users.GetByUserNameAsync(normalizedUserName, cancellationToken);
        if (existing is not null)
        {
            return !existing.IsActive
                ? Errors.User.UsernameAlreadyExistsInactive
                : Errors.User.UsernameAlreadyExists;
        }

        var passwordHash = _passwordHasher.HashPassword(request.Password);
        var user = new User(
            normalizedUserName,
            request.FullName.Trim(),
            passwordHash,
            request.Role,
            mustChangePassword: true,
            isActive: true);

        // The audit row names the new identity id, so save twice inside one transaction (R6.11).
        await uow.BeginTransactionAsync(cancellationToken);
        uow.Users.Add(user);
        await uow.SaveChangesAsync(cancellationToken);
        await uow.AddAuditAsync(
            action: "UserCreated",
            userId: _currentUser.UserId,
            workstationId: _currentWorkstation.WorkstationId,
            entityName: nameof(User),
            entityId: user.Id.ToString(),
            detailsJson: AuditDetails.ToJson(new { user.UserName, Role = user.Role.ToString() }),
            cancellationToken: cancellationToken);

        await uow.SaveChangesAsync(cancellationToken);
        await uow.CommitAsync(cancellationToken);

        return user.ToDto();
    }

    public async Task<Result<UserDto>> UpdateRoleAsync(int id, UserRole newRole, string? confirmationToken = null, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.Has(Permission.ManageUsers))
        {
            return Errors.General.Forbidden;
        }

        // ADR-034 rule 4: the user typed their own password again just now.
        if (!_confirmations.TryConsume(confirmationToken, _currentUser, _currentWorkstation))
        {
            return Errors.Auth.PasswordConfirmationRequired;
        }

        if (_currentUser.UserId.HasValue && _currentUser.UserId.Value == id)
        {
            return Errors.User.CannotChangeOwnRole;
        }

        await using var uow = _uowFactory.Create();
        var user = await uow.Users.GetByIdAsync(id, cancellationToken);
        if (user is null)
        {
            return Errors.User.NotFound;
        }

        user.SetRole(newRole);
        await uow.AddAuditAsync(
            action: "UserRoleChanged",
            userId: _currentUser.UserId,
            workstationId: _currentWorkstation.WorkstationId,
            entityName: nameof(User),
            entityId: user.Id.ToString(),
            detailsJson: AuditDetails.ToJson(new { NewRole = newRole.ToString() }),
            cancellationToken: cancellationToken);

        await uow.SaveChangesAsync(cancellationToken);

        return user.ToDto();
    }

    public async Task<Result> ResetPasswordAsync(int id, string temporaryPassword, string? confirmationToken = null, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.Has(Permission.ManageUsers))
        {
            return Errors.General.Forbidden;
        }

        // ADR-034 rule 4: the user typed their own password again just now.
        if (!_confirmations.TryConsume(confirmationToken, _currentUser, _currentWorkstation))
        {
            return Errors.Auth.PasswordConfirmationRequired;
        }

        if (string.IsNullOrWhiteSpace(temporaryPassword) || temporaryPassword.Length < 8)
        {
            return Errors.General.ValidationFailed([new ValidationError("temporaryPassword", "PasswordTooShort", "Password must be at least 8 characters.")]);
        }

        await using var uow = _uowFactory.Create();
        var user = await uow.Users.GetByIdAsync(id, cancellationToken);
        if (user is null)
        {
            return Errors.User.NotFound;
        }

        var hash = _passwordHasher.HashPassword(temporaryPassword);
        user.ChangePassword(hash, mustChangePassword: true);
        user.ResetLockout();

        await uow.AddAuditAsync(
            action: "UserPasswordReset",
            userId: _currentUser.UserId,
            workstationId: _currentWorkstation.WorkstationId,
            entityName: nameof(User),
            entityId: user.Id.ToString(),
            cancellationToken: cancellationToken);

        await uow.SaveChangesAsync(cancellationToken);

        return Result.Success();
    }

    public async Task<Result> DeactivateAsync(int id, string? confirmationToken = null, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.Has(Permission.ManageUsers))
        {
            return Errors.General.Forbidden;
        }

        // ADR-034 rule 4: the user typed their own password again just now.
        if (!_confirmations.TryConsume(confirmationToken, _currentUser, _currentWorkstation))
        {
            return Errors.Auth.PasswordConfirmationRequired;
        }

        if (_currentUser.UserId.HasValue && _currentUser.UserId.Value == id)
        {
            return Errors.User.CannotDeactivateSelf;
        }

        await using var uow = _uowFactory.Create();
        var user = await uow.Users.GetByIdAsync(id, cancellationToken);
        if (user is null)
        {
            return Errors.User.NotFound;
        }

        user.Deactivate();
        await uow.AddAuditAsync(
            action: "UserDeactivated",
            userId: _currentUser.UserId,
            workstationId: _currentWorkstation.WorkstationId,
            entityName: nameof(User),
            entityId: user.Id.ToString(),
            cancellationToken: cancellationToken);

        await uow.SaveChangesAsync(cancellationToken);

        return Result.Success();
    }

    public async Task<Result> ReactivateAsync(int id, string? confirmationToken = null, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.Has(Permission.ManageUsers))
        {
            return Errors.General.Forbidden;
        }

        // ADR-034 rule 4: the user typed their own password again just now.
        if (!_confirmations.TryConsume(confirmationToken, _currentUser, _currentWorkstation))
        {
            return Errors.Auth.PasswordConfirmationRequired;
        }

        await using var uow = _uowFactory.Create();
        var user = await uow.Users.GetByIdAsync(id, cancellationToken);
        if (user is null)
        {
            return Errors.User.NotFound;
        }

        user.Activate();
        await uow.AddAuditAsync(
            action: "UserReactivated",
            userId: _currentUser.UserId,
            workstationId: _currentWorkstation.WorkstationId,
            entityName: nameof(User),
            entityId: user.Id.ToString(),
            cancellationToken: cancellationToken);

        await uow.SaveChangesAsync(cancellationToken);

        return Result.Success();
    }
}
