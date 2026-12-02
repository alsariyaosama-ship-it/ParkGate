using ParkGate.Domain.Entities;
using ParkGate.Domain.Enums;

namespace ParkGate.Application.Security;

/// <summary>
/// In-memory singleton context managing the active user session. Permissions are the role's permissions
/// filtered by the current workstation's type (<see cref="WorkstationPolicy"/>, ADR-034).
/// </summary>
public sealed class CurrentUserContext(ICurrentWorkstation workstation) : ICurrentUserSession
{
    private readonly object _lock = new();
    private readonly ICurrentWorkstation _workstation = workstation ?? throw new ArgumentNullException(nameof(workstation));

    public int? UserId { get; private set; }
    public string? UserName { get; private set; }
    public string? FullName { get; private set; }
    public UserRole? Role { get; private set; }
    public bool IsAuthenticated => UserId.HasValue;

    public void SetUser(User user)
    {
        ArgumentNullException.ThrowIfNull(user);

        lock (_lock)
        {
            UserId = user.Id;
            UserName = user.UserName;
            FullName = user.FullName;
            Role = user.Role;
        }
    }

    public void SetUser(int userId, string userName, string fullName, UserRole role)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userName);
        ArgumentException.ThrowIfNullOrWhiteSpace(fullName);

        lock (_lock)
        {
            UserId = userId;
            UserName = userName;
            FullName = fullName;
            Role = role;
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            UserId = null;
            UserName = null;
            FullName = null;
            Role = null;
        }
    }

    public bool Has(Permission permission)
    {
        lock (_lock)
        {
            return Role.HasValue && Grants(Role.Value, permission);
        }
    }

    public bool HasAny(params Permission[] permissions)
    {
        lock (_lock)
        {
            return Role.HasValue && permissions.Any(p => Grants(Role.Value, p));
        }
    }

    public bool IsInRole(UserRole role)
    {
        lock (_lock)
        {
            return Role.HasValue && Role.Value == role;
        }
    }

    private bool Grants(UserRole role, Permission permission) =>
        RolePermissions.HasPermission(role, permission) && WorkstationPolicy.Allows(_workstation.Type, permission);
}
