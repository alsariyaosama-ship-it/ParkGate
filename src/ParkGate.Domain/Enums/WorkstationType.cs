namespace ParkGate.Domain.Enums;

/// <summary>
/// What a workstation is used for. The type decides which permissions a session on it can use (ADR-034).
/// </summary>
public enum WorkstationType : byte
{
    /// <summary>Entry desk: check-in and gift issue only. Existing workstations are entry desks.</summary>
    EntryDesk = 1,

    /// <summary>Electronic gate (F2, deferred).</summary>
    Gate = 2,

    /// <summary>Games-ticket desk: gift redemption only.</summary>
    GamesDesk = 3,

    /// <summary>Office: management, reports, audit, backup and workstations.</summary>
    Office = 4
}
