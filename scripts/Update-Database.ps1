<#
.SYNOPSIS
    Backs up the ParkGate database, then applies the EF Core migrations. Run it by hand on the server, as
    Administrator, after installing or upgrading ParkGate and before Setup-ProductionDatabase.ps1.

.DESCRIPTION
    The installer no longer applies migrations (2026-12-01): an upgrade from 1.0.0 stopped on
    AdoptEntryCards because 1.0.0 created the entry-card tables itself, outside migrations (ADR-030).
    This script, in order:
      1. Takes a full backup with backup.ps1 (skip with -SkipBackup only if you made one yourself).
      2. If AdoptEntryCards is not applied yet and the 1.0.0 entry-card objects exist in dbo, moves them,
         with their rows, to the schema legacy_v100. Nothing is deleted; the migration then creates the new
         tables. The old cards cannot be read by 1.2.0 (different columns), so they must be issued again.
      3. Runs the migration bundle with the administrator's Windows account.
      4. Lists the last applied migrations.
    It is safe to run again: steps 2 and 3 do nothing when the database is already up to date.

.EXAMPLE
    & "C:\Program Files\ParkGate\scripts\Update-Database.ps1"
#>
[CmdletBinding()]
param(
    [string]$SqlServer = ".\SQLEXPRESS",
    [string]$Database = "ParkGate",
    [string]$MigrationBundlePath = "",
    [string]$BackupDirectory = "C:\ParkGate_Backups",
    [switch]$SkipBackup,
    [switch]$NoPause
)

$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest

trap {
    Write-Host "ERROR: $_" -ForegroundColor Red
    Write-Host "The database was not changed by the failed step. Send this screen to the developer." -ForegroundColor Yellow
    if (-not $NoPause) { [void](Read-Host "Press Enter to close") }
    exit 1
}

if ($Database -notmatch '^[A-Za-z_][A-Za-z0-9_]{0,63}$') {
    throw "Database may contain only letters, digits and underscores."
}

$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw "Run this script from PowerShell opened as Administrator (the backup needs it)."
}

if ([string]::IsNullOrWhiteSpace($MigrationBundlePath)) {
    $MigrationBundlePath = Join-Path (Split-Path -Parent $PSScriptRoot) "database\ParkGate.Migrations.exe"
}

if (-not (Test-Path -LiteralPath $MigrationBundlePath -PathType Leaf)) {
    throw "Migration bundle was not found at '$MigrationBundlePath'. Install ParkGate in server mode, or pass -MigrationBundlePath."
}

$LegacySchema = "legacy_v100"
$AdoptMigrationSuffix = "_AdoptEntryCards"
# 1.0.0 objects from the removed scripts/001_EntryCards.sql. Code objects first, then tables (children before parents).
$LegacyObjects = @(
    @{ Name = "vw_EntryCardLookup";        Type = "V" },
    @{ Name = "usp_IssueEntryCard";        Type = "P" },
    @{ Name = "usp_RevokeEntryCard";       Type = "P" },
    @{ Name = "usp_RegisterQrSigningKey";  Type = "P" },
    @{ Name = "CardScanLog";               Type = "U" },
    @{ Name = "EntryCards";                Type = "U" },
    @{ Name = "QrSigningKeys";             Type = "U" }
)

$databaseConnection = "Server=$SqlServer;Database=$Database;Integrated Security=True;TrustServerCertificate=True"
$migrationConnection = "Server=$SqlServer;Database=$Database;Trusted_Connection=True;MultipleActiveResultSets=True;TrustServerCertificate=True"

function Invoke-DatabaseSql {
    param([string]$Sql, [switch]$Scalar, [System.Data.SqlClient.SqlTransaction]$Transaction, [System.Data.SqlClient.SqlConnection]$Connection)

    $command = $Connection.CreateCommand()
    $command.CommandText = $Sql
    if ($Transaction) { $command.Transaction = $Transaction }
    if ($Scalar) { return $command.ExecuteScalar() }
    [void]$command.ExecuteNonQuery()
}

function Test-DatabaseExists {
    $master = New-Object System.Data.SqlClient.SqlConnection "Server=$SqlServer;Database=master;Integrated Security=True;TrustServerCertificate=True"
    try {
        $master.Open()
        $id = Invoke-DatabaseSql -Connection $master -Scalar "SELECT DB_ID(N'$Database')"
        return ($id -ne $null -and $id -isnot [DBNull])
    }
    finally { $master.Dispose() }
}

Write-Host "Target: $SqlServer / $Database"
$databaseExists = Test-DatabaseExists

# -- 1. Backup ----------------------------------------------------------------
if (-not $databaseExists) {
    Write-Host "1. Backup skipped: the database does not exist yet (new installation)."
}
elseif ($SkipBackup) {
    Write-Host "1. Backup skipped (-SkipBackup)." -ForegroundColor Yellow
}
else {
    Write-Host "1. Backing up $Database to $BackupDirectory ..."
    & (Join-Path $PSScriptRoot "backup.ps1") -ServerInstance $SqlServer -DatabaseName $Database -BackupDirectory $BackupDirectory
    $latest = Get-ChildItem -Path $BackupDirectory -Filter "${Database}_*.bak" -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if ($null -eq $latest -or $latest.LastWriteTime -lt (Get-Date).AddMinutes(-10)) {
        throw "No new backup file was found in $BackupDirectory. Fix the backup before changing the database."
    }
    Write-Host "   Backup: $($latest.FullName)" -ForegroundColor Green
}

# -- 2. Move the 1.0.0 entry-card objects out of the way ----------------------
if ($databaseExists) {
    $connection = New-Object System.Data.SqlClient.SqlConnection $databaseConnection
    try {
        $connection.Open()
        $historyExists = Invoke-DatabaseSql -Connection $connection -Scalar "SELECT COUNT(*) FROM sys.tables WHERE name = N'__EFMigrationsHistory' AND schema_id = SCHEMA_ID(N'dbo')"
        $adopted = 0
        if ($historyExists -gt 0) {
            $adopted = Invoke-DatabaseSql -Connection $connection -Scalar "SELECT COUNT(*) FROM dbo.__EFMigrationsHistory WHERE MigrationId LIKE N'%$AdoptMigrationSuffix'"
        }

        $present = @($LegacyObjects | Where-Object {
            (Invoke-DatabaseSql -Connection $connection -Scalar "SELECT COUNT(*) FROM sys.objects WHERE schema_id = SCHEMA_ID(N'dbo') AND name = N'$($_.Name)' AND type = N'$($_.Type)'") -gt 0
        })

        if ($adopted -gt 0 -or $present.Count -eq 0) {
            Write-Host "2. No 1.0.0 entry-card objects to move."
        }
        else {
            Write-Host "2. Moving $($present.Count) 1.0.0 entry-card objects to schema $LegacySchema (nothing is deleted) ..."
            $transaction = $connection.BeginTransaction()
            try {
                if ((Invoke-DatabaseSql -Connection $connection -Transaction $transaction -Scalar "SELECT COUNT(*) FROM sys.schemas WHERE name = N'$LegacySchema'") -eq 0) {
                    Invoke-DatabaseSql -Connection $connection -Transaction $transaction "EXEC(N'CREATE SCHEMA [$LegacySchema]')"
                }

                foreach ($object in $present) {
                    $clash = Invoke-DatabaseSql -Connection $connection -Transaction $transaction -Scalar "SELECT COUNT(*) FROM sys.objects WHERE schema_id = SCHEMA_ID(N'$LegacySchema') AND name = N'$($object.Name)'"
                    if ($clash -gt 0) {
                        throw "$LegacySchema.$($object.Name) already exists. Move or rename it by hand, then run this script again."
                    }

                    $rows = ""
                    if ($object.Type -eq "U") {
                        $rows = " ({0} rows)" -f (Invoke-DatabaseSql -Connection $connection -Transaction $transaction -Scalar "SELECT COUNT_BIG(*) FROM [dbo].[$($object.Name)]")
                    }

                    Invoke-DatabaseSql -Connection $connection -Transaction $transaction "ALTER SCHEMA [$LegacySchema] TRANSFER [dbo].[$($object.Name)]"
                    Write-Host "   dbo.$($object.Name) -> $LegacySchema.$($object.Name)$rows"
                }

                $transaction.Commit()
                Write-Host "   Done. Old QR entry cards must be issued again from the desk." -ForegroundColor Green
            }
            catch {
                $transaction.Rollback()
                throw
            }
        }
    }
    finally { $connection.Dispose() }
}
else {
    Write-Host "2. Nothing to move (new installation)."
}

# -- 3. Migrations ------------------------------------------------------------
Write-Host "3. Applying migrations with $MigrationBundlePath ..."
& $MigrationBundlePath --connection $migrationConnection
if ($LASTEXITCODE -ne 0) {
    throw "Migration bundle failed with exit code $LASTEXITCODE."
}

# -- 4. Result ----------------------------------------------------------------
$connection = New-Object System.Data.SqlClient.SqlConnection $databaseConnection
try {
    $connection.Open()
    $command = $connection.CreateCommand()
    $command.CommandText = "SELECT TOP (5) MigrationId FROM dbo.__EFMigrationsHistory ORDER BY MigrationId DESC"
    $reader = $command.ExecuteReader()
    Write-Host "4. Last applied migrations:"
    while ($reader.Read()) { Write-Host "   $($reader.GetString(0))" }
    $reader.Close()
}
finally { $connection.Dispose() }

Write-Host "Database is up to date. Next: Setup-ProductionDatabase.ps1 (SQL login, connection file, firewall)." -ForegroundColor Green
if (-not $NoPause) { [void](Read-Host "Press Enter to close") }
