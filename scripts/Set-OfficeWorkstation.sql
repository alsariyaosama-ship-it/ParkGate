/*
    Set-OfficeWorkstation.sql  —  ParkGate 1.2 (phase F11, ADR-034)

    Makes one machine the office workstation (management, reports, users, settings, workstations).
    Run it in SQL Server Management Studio on the server, as an administrator of the database, when:
      * upgrading an existing installation (all machines are entry desks after the upgrade, so nobody can
        reach management until one machine is the office), or
      * the office machine is lost or replaced.

    The app never promotes a machine itself because no office exists: a forgotten admin session on a desk
    would claim it. This script is the only way besides the first-run admin creation.

    How to use:
      1. Open the ParkGate program once on the target machine and log in, so it is registered.
         (Its name is shown in the status bar, and in Windows: Settings > System > About > Device name.)
      2. In SSMS, open this file, set @MachineName below, select the ParkGate database and press Execute.
      3. Log out and log in again on that machine: it opens as the office.

    Safe to run again: the machine is simply kept as the office. Other offices are left as they are.
*/

SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @MachineName nvarchar(64) = N'PUT-MACHINE-NAME-HERE';   -- <== the computer name of the new office

DECLARE @OfficeType tinyint = 4;   -- WorkstationType.Office (DATABASE.md §2)
DECLARE @Name nvarchar(64) = UPPER(LTRIM(RTRIM(@MachineName)));
DECLARE @WorkstationId int;
DECLARE @OldType tinyint;

IF @Name = N'' OR @Name = N'PUT-MACHINE-NAME-HERE'
BEGIN
    RAISERROR(N'Set @MachineName to the computer name of the office machine first.', 16, 1);
    RETURN;
END;

BEGIN TRANSACTION;

SELECT @WorkstationId = Id, @OldType = [Type]
FROM dbo.Workstations WITH (UPDLOCK, HOLDLOCK)
WHERE MachineName = @Name;

IF @WorkstationId IS NULL
BEGIN
    ROLLBACK TRANSACTION;
    RAISERROR(N'No workstation named %s. Open ParkGate on that machine and log in once, then run this again.', 16, 1, @Name);
    RETURN;
END;

UPDATE dbo.Workstations
SET [Type] = @OfficeType, IsActive = 1
WHERE Id = @WorkstationId;

-- Who ran it is outside the app, so UserId is NULL; the details say it was this script.
INSERT INTO dbo.AuditLogs (AtUtc, UserId, WorkstationId, [Action], EntityName, EntityId, DetailsJson)
VALUES (
    SYSUTCDATETIME(), NULL, @WorkstationId, N'WorkstationUpdated', N'Workstation', CAST(@WorkstationId AS nvarchar(50)),
    CONCAT(N'{"Source":"Set-OfficeWorkstation.sql","MachineName":"', @Name, N'","OldType":"',
           CASE @OldType WHEN 1 THEN N'EntryDesk' WHEN 2 THEN N'Gate' WHEN 3 THEN N'GamesDesk' WHEN 4 THEN N'Office' END,
           N'","Type":"Office"}'));   -- type names as the app writes them (WorkstationService)

COMMIT TRANSACTION;

SELECT Id, MachineName, DisplayName,
       CASE [Type] WHEN 1 THEN N'Entry desk' WHEN 2 THEN N'Gate' WHEN 3 THEN N'Games desk' WHEN 4 THEN N'Office' END AS [Type],
       IsActive
FROM dbo.Workstations
ORDER BY [Type] DESC, MachineName;

PRINT CONCAT(N'Done: ', @Name, N' is now the office. Log in again on that machine.');
