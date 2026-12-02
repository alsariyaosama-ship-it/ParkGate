namespace ParkGate.Application.Security;

/// <summary>
/// Single-use proof that the signed-in user typed their own password again just now (ADR-034 rule 4). Creating users,
/// changing a role or password, saving settings and changing a workstation type need one, so a session left open in
/// the office cannot be used for them. Same mechanics as <see cref="SupervisorApprovalStore"/>: in memory, two minutes,
/// bound to the workstation, spent on first use; it is also bound to the user who confirmed.
/// </summary>
public sealed class PasswordConfirmationStore
{
    private readonly SupervisorApprovalStore _tokens;

    public PasswordConfirmationStore(TimeProvider? timeProvider = null)
    {
        _tokens = new SupervisorApprovalStore(timeProvider);
    }

    /// <summary>Issues a token for a user whose password was just verified, on this workstation.</summary>
    public string Issue(int userId, int? workstationId) => _tokens.Issue(userId, workstationId);

    /// <summary>Spends the token; true only for the same signed-in user on the same workstation, before expiry.</summary>
    public bool TryConsume(string? token, ICurrentUser currentUser, ICurrentWorkstation currentWorkstation)
    {
        if (currentUser.UserId is not int userId)
        {
            return false;
        }

        return _tokens.TryConsume(token, currentWorkstation.WorkstationId, out var confirmedUserId) && confirmedUserId == userId;
    }
}
