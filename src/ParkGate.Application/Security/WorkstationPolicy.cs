using ParkGate.Domain.Enums;

namespace ParkGate.Application.Security;

/// <summary>
/// Which permissions a session may use on each workstation type (ADR-034). A permission is granted only when the
/// user's role has it <b>and</b> this policy allows it on the current workstation.
/// </summary>
public static class WorkstationPolicy
{
    private static readonly HashSet<Permission> EntryDesk =
        [Permission.CheckIn, Permission.ViewTodayDeskEntries, Permission.IssueGift];

    // Gifts are redeemed only here, never at an entry desk, whatever the role or settings (ADR-034 rule 1).
    private static readonly HashSet<Permission> GamesDesk = [Permission.RedeemGift];

    private static readonly HashSet<Permission> Office =
        Enum.GetValues<Permission>().Except(EntryDesk).Except(GamesDesk).ToHashSet();

    /// <summary>
    /// True when a session on a workstation of <paramref name="type"/> may use <paramref name="permission"/>.
    /// An unregistered workstation (<c>null</c>) and the F2 gate allow nothing.
    /// </summary>
    public static bool Allows(WorkstationType? type, Permission permission) => type switch
    {
        WorkstationType.EntryDesk => EntryDesk.Contains(permission),
        WorkstationType.GamesDesk => GamesDesk.Contains(permission),
        WorkstationType.Office => Office.Contains(permission),
        _ => false
    };
}
