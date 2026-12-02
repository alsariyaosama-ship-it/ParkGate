# ParkGate — Architecture Decision Records

Append-only. To change a decision, add a new ADR that supersedes the old one and mark the old one `Superseded by ADR-xxx`. Format: Status · Context · Decision · Consequences.

---

### ADR-001 — .NET 10 LTS, C#, Windows Forms
- **Status:** Accepted (2026-10-04)
- **Context:** Client requested WinForms + C#. .NET 8 support ends Nov 2026; .NET 10 is the current LTS.
- **Decision:** Target `net10.0` for Domain/Application/Infrastructure and `net10.0-windows` for the UI.
- **Consequences:** Core layers stay Windows-independent and reusable by a future gate service or cloud worker.

### ADR-002 — Clean Architecture in 4 production projects
- **Status:** Accepted; ADR-018 adds a fifth project, `ParkGate.SyncAgent` (plus the separate `web/` Laravel app, ADR-019)
- **Context:** Client asked for clean architecture, max 4 layers, DI and SOLID.
- **Decision:** Domain, Application, Infrastructure, WinForms. Dependency rule in AGENTS.md §3, enforced by `ParkGate.ArchitectureTests`.
- **Consequences:** Slightly more ceremony than a 2-tier app; rules testable without UI or DB.

### ADR-003 — EF Core with `IDbContextFactory`, unit of work per use case
- **Status:** Accepted
- **Context:** WinForms has no request scope; long-lived `DbContext` instances cause stale data, growing change trackers and threading bugs.
- **Decision:** `AddDbContextFactory`; Application uses `IUnitOfWorkFactory.Create()` per use case; disposed at the end.
- **Consequences:** No context shared between forms; each operation sees fresh data.

### ADR-004 — Database clock is the only time source; store UTC
- **Status:** Accepted
- **Context:** Several desk PCs may have wrong clocks; cooldown must be consistent.
- **Decision:** Rules and timestamps use `SYSUTCDATETIME()`. Store UTC, display in `Park.TimeZoneId`. Persist `BusinessDate` for reports.
- **Consequences:** One extra lightweight query per check-in; correct results regardless of client clocks; cloud-ready timestamps.

### ADR-005 — Cooldown concurrency via row lock + denormalized `LastGrantedEntryUtc`
- **Status:** Accepted; the row lock is superseded by ADR-026 since R6.13 (the denormalized `LastGrantedEntryUtc` stays)
- **Context:** Two desks could check in the same holder at the same moment.
- **Decision:** Transaction with `UPDLOCK, ROWLOCK` on the holder row, evaluate policy in Domain, insert attempt, update `LastGrantedEntryUtc`, commit (DATABASE.md §4).
- **Consequences:** Business rule stays in C# and unit-testable; correctness guaranteed by the DB lock; an integration test guards it.

### ADR-006 — Eligibility as a strategy (`IEntryEligibilityPolicy`)
- **Status:** Accepted
- **Context:** Client wants the window configurable; other organizations or "once per day" rules may come.
- **Decision:** Strategy interface; MVP ships `RollingWindowEligibilityPolicy`. Duration configurable globally and per organization.
- **Consequences:** New policy = new class + registration, no edits to existing logic.

### ADR-007 — Log denied attempts with dedupe
- **Status:** Accepted
- **Context:** Denials are operationally important (abuse, disputes) but repeated lookups would flood the table.
- **Decision:** Log every denial; skip if same holder + workstation was denied within `Entry.DenialDedupMinutes`.
- **Consequences:** Reliable denial reports without noise.

### ADR-008 — Sequential GUID keys for holders and attempts
- **Status:** Accepted
- **Context:** Future cloud sync (F3) and possibly multiple parks could merge data from several databases.
- **Decision:** `uniqueidentifier` keys with EF sequential generation for `Beneficiaries` and `EntryAttempts`; `int` identity for lookup/admin tables; `bigint` for `AuditLogs`.
- **Consequences:** Merge-safe IDs with low index fragmentation; slightly larger keys.

### ADR-009 — Companions as rows per age category
- **Status:** Accepted
- **Context:** Categories (بالغ/طفل/رضيع) may change or grow.
- **Decision:** `AgeCategories` lookup + `EntryAttemptCompanions(EntryAttemptId, AgeCategoryId, Count)`; `TotalPersons` stored on the attempt.
- **Consequences:** Adding a category needs no schema change; reports pivot by category.

### ADR-010 — No MediatR, AutoMapper or FluentAssertions v8+
- **Status:** Accepted
- **Context:** These moved to commercial licensing; they add indirection a small desktop app does not need.
- **Decision:** Plain application services, manual mapping, Shouldly for assertions.
- **Consequences:** Less magic, no license exposure for the client.

### ADR-011 — Migrations applied by deployment, not by every client
- **Status:** Accepted
- **Context:** Several desks start the app; silent auto-migration from any client is risky and needs elevated DB rights.
- **Decision:** Ship an EF migration bundle run with a migration login on the server. The app checks pending migrations at startup and refuses to run with a clear Arabic message.
- **Consequences:** App login can be least-privilege; upgrades are explicit.

### ADR-012 — No default admin password; first-run wizard
- **Status:** Accepted
- **Context:** A default password in the repo or installer is a common breach.
- **Decision:** If `Users` is empty, the first-run wizard creates the Admin.
- **Consequences:** Installation step documented in DEPLOYMENT.md.

### ADR-013 — QR token is opaque; store only its hash (F1)
- **Status:** Superseded by ADR-028 (F1 was built with signed tokens)
- **Context:** QR must not expose personal data and must be revocable.
- **Decision:** Random ≥128-bit token, SHA-256 hash stored, reprint = new token.
- **Consequences:** A leaked DB cannot be used to forge QR codes.

### ADR-014 — Arabic UI text in resources; English code
- **Status:** Accepted
- **Decision:** All UI strings in `Strings.resx`; identifiers, comments, commits and docs in English.
- **Consequences:** Consistent wording, easy future localization, clean diffs.

### ADR-015 — `Result` for expected failures
- **Status:** Accepted
- **Decision:** Use cases return `Result`/`Result<T>` with error codes; exceptions only for unexpected failures; UI maps codes to Arabic.
- **Consequences:** Predictable flows, no exception-driven control flow at the desk.

### ADR-016 — Git workflow
- **Status:** Accepted
- **Decision:** Branch per phase, Conventional Commits with task IDs, push every session, PR per phase reviewed by the user, CI on Windows runner (unit + architecture tests).
- **Consequences:** Every session leaves a recoverable, reviewable state on GitHub.

### ADR-017 — Cairo primary Arabic typography
- **Status:** Accepted
- **Context:** The application UI is entirely in Arabic (RTL). Segoe UI was the initial standard font, but Cairo provides superior Arabic legibility, modern calligraphic balance, and aesthetics for kiosks and desktop screens.
- **Decision:** Adopt Google Font **Cairo** as the primary typography. Embed `Cairo.ttf` in `ParkGate.WinForms` resources, manage loading via `AppFont` and `PrivateFontCollection` with fallback to `Segoe UI`, and set globally via `Application.SetDefaultFont` and `RtlFormBase`.
- **Consequences:** Beautiful, uniform Arabic typography across all client PCs without external font dependencies.

### ADR-018 — Standalone Sync Agent Service Project (`ParkGate.SyncAgent`)
- **Status:** Accepted
- **Context:** Cloud dashboard synchronization (Phase F3) requires a robust background worker that pushes outbox events to the cloud API without impacting desk operator responsiveness. The user decided to adopt a standalone service application model matching the proven `HRSys.SyncAgent` pattern.
- **Decision:** Introduce a standalone Worker Service project `src/ParkGate.SyncAgent` targeting `net10.0`. It runs as a Windows Service (via `Microsoft.Extensions.Hosting.WindowsServices`) or interactive console, reads DB connection from `%ProgramData%\ParkGate\connection.dat` (DPAPI), processes the transactional outbox table in batches, deduplicates mutations (Last-Write-Wins), ~~encrypts sensitive beneficiary fields (AES)~~ *(superseded by ADR-021: phone and national ID are not synced at all)*, and pushes batches to the cloud endpoint with immediate pruning of successful records.
- **Consequences:** Increases approved production projects from 4 to 5. Decouples synchronization resilience and execution lifecycle from desk user logins.

### ADR-019 — Laravel for Cloud Web Application and Dashboard
- **Status:** Accepted
- **Context:** Cloud dashboard (Phase F3 / Cloud Reporting) requires a server-side web application and REST API endpoint to ingest the SyncAgent's push payload (`/api/sync/push`) and display cloud dashboards and management reports.
- **Decision:** Use **Laravel** (PHP) as the framework for the cloud web application, API, and control panel.
- **Consequences:** SyncAgent will post JSON batches to Laravel API endpoints; Laravel will authenticate via API key, ~~receive AES-256 encrypted fields~~ *(superseded by ADR-021)*, process/store synchronization data, and render the web dashboard.

---

### ADR-020 — Gift Vouchers: ECDSA with separate signing context, EF-managed table, rolling interval, companion limit
- **Status:** Accepted (2026-10-29)
- **Context:** Phase F5 adds gift vouchers issued at the gate and redeemed at the rides window. Decisions required on: signing, storage, interval semantics, companion limit.
- **Decision:**
  1. **Signing context:** Gift QR tokens use the same ECDSA P-256 / SHA-256 infrastructure as entry cards (`QrTokenFormat`) but a separate context string `"ParkGate.GiftVoucher/v1"` so a gift QR can never be accepted at the entry desk and vice versa.
  2. **Storage:** `GiftVouchers` is an EF Core-managed table (entity + `IEntityTypeConfiguration`), not a raw SQL table like `EntryCards`. Migration: `AddGiftVouchersAndCompanionLimit`.
  3. **Rolling interval:** gift eligibility uses a rolling window of days (`GiftIntervalDays` per org, default 30) measured from the last non-voided voucher's `IssuedAtUtc`, matching BR-03/BR-04 style.
  4. **Companion limit:** `MaxFreeCompanions` per org (NULL = no limit). Infants (age category `IsCompanionLimitExempt = true`) do not count. Exceeding the limit **rejects** check-in; no supervisor override.
  5. **Cloud sync:** `GiftVoucher` is NOT added to `OutboxEntityExtractor.SyncableTypes` in Phase F5. *(Superseded by ADR-022: it is synced from R2.7.)*
  6. **Keyboard shortcuts:** F6 = issue gift, F7 = supervisor override gift (added to AGENTS.md §5.11).
- **Consequences:** Existing entry-card QRs continue to verify unchanged (regression-tested). New `GiftVouchers` table isolated from the sync outbox. Companion limit enforced server-side in `CheckInService`.

---

### ADR-021 — Phone and national ID never leave the park
- **Status:** Accepted (Osama, Q-R2, 2026-11-12; Q-R2b, 2026-11-13)
- **Context:** The cloud only needs aggregates and holder names. Field-level AES encryption (ADR-018/019) added a shared key to distribute, a double-encryption bug after a failed push (R2.1), and still put personal data on a shared host.
- **Decision:** `Phone` and `NationalId` are excluded from the `Beneficiary` outbox payload by an explicit per-entity exclusion list in `OutboxEntityExtractor`. The cloud has no columns for them. `PayloadEncryptionService`, `AesHelper`, `CloudApiOptions.AesKey` and `PARKGATE_AES_KEY` are removed. `Notes` and `StatusReason` keep syncing (Q-R2b). Migration `PurgeSensitiveBeneficiaryOutbox` deletes pending Beneficiary rows and re-queues one clean row per holder. The cloud rejects a payload that is not a JSON object (422) instead of skipping it.
- **Consequences:** No key management between the park and the host. Old cloud rows are not migrated: the web schema is unreleased and is edited in place (R2.6).

---

### ADR-022 — Gift vouchers sync to the cloud, without the redeemable token
- **Status:** Proposed (R2.7; the token exclusion is the agent's choice, awaiting Osama's approval)
- **Context:** ADR-020 item 5 kept `GiftVoucher` out of the outbox for Phase F5 only. The remediation plan (R2.7) needs gift totals on the cloud dashboard and reports. The voucher `Token` is the bearer credential printed on the QR card, and the cloud only reports on vouchers.
- **Decision:** `GiftVoucher` is in `OutboxEntityExtractor.SyncableTypes`. An exclusion entry removes `Token` and `KeyId` from its payload, and the cloud `gift_vouchers` table has no such columns. The cloud ingests `GiftVoucher` after `Beneficiary` in dependency order. Organization gift policy and companion limit (`MaxFreeCompanions`, `GiftEnabled`, `GiftValue`, `GiftIntervalDays`) and `AgeCategory.IsCompanionLimitExempt` were already in those payloads and now get cloud columns. Migration `RequeueGiftAndPolicyOutbox` queues one current-state row per existing organization, age category and voucher. Dashboard and reports group vouchers by issue `BusinessDate`, which equals the redeem date because a voucher expires on the day it is issued.
- **Consequences:** A leaked cloud database cannot redeem vouchers. The web schema stays unreleased and is edited in place.

---

### ADR-023 — Supervisor approval is a single-use token, not a user id
- **Status:** Proposed (R3.2, awaiting Osama's approval)
- **Context:** `OverrideEntryAsync`, `VoidEntryAsync` and the gift override and void accepted a bare `SupervisorUserId` from the UI and trusted it after a role lookup. Any caller could name a supervisor without their password, and `SupervisorAuthDialog` approved as user 1 when no auth service was injected.
- **Decision:** `IAuthService.AuthorizeSupervisorAsync(userName, password)` (replacing `ValidateSupervisorCredentialsAsync`) checks the credentials and issues a token from `SupervisorApprovalStore`: 32 random bytes, in memory, valid for two minutes, bound to the current workstation, consumed on first use (also on a wrong desk). The four use cases take the token, resolve the approver from it, and still check the approver's role and active state in the database. A user who holds the permission approves themselves without a token, as before. The token is spent only after the request passes validation. An invalid, expired, reused or foreign token returns `Auth.SupervisorRequired`. The dialog's fallback is removed.
- **Consequences:** No schema change. Tokens do not survive a restart of the desk app (the supervisor signs in again). Approvals cannot move between desks.

---

### ADR-024 — The organization's card is the source of truth for free entry
- **Status:** Accepted (Osama and the park management, 2026-11-16; risk and mitigations updated 2026-11-18)
- **Context:** The desk operator issues free entry and the gate attendant only sees what the desk hands out. The park management accepts that a holder may lend their card to someone else. Stronger checks (phone verification, the organization's employee list) are not available today.
- **Decision:**
  1. A free entry requires the physical card issued by the holder's organization. The card number is the reference; the park's QR is only a faster way to find the holder and never replaces the card. The desk operator checks the card, and the gate attendant checks it again.
  2. The park management vets the desk operators. Collusion between the desk and the gate is handled by supervision and cameras, as it already is for paid tickets.
  3. The remaining risk is a **forged card**: once its number is registered it works like a genuine card, and several forged numbers can spread ("snowball"). Copies of one number cannot multiply entries, because the cooldown (BR-03) applies per number.
  4. Mitigations (SPEC §9 F8): entry only on the organization's allowed weekdays (BR-27, gifts too, BR-28), and a non-blocking alert when a card number does not match the organization's usual numbering pattern (BR-29). A new numbering pattern is accepted only by an Admin, never automatically, so a forger cannot teach the system a forged pattern.
  5. Two stronger measures are recommendations to the park management and are not built: phone verification (SPEC §9 F6) and the organization's card-number list (SPEC §9 F7).
- **Consequences:** F8 adds two columns to `Organizations`, two tables and two enum values (DATABASE.md §3.1, §3.13, §3.14). Staff noticing a card that does not look genuine stays the first line of defence.

---

### ADR-025 — Data access is EF Core only
- **Status:** Accepted (Osama, 2026-11-18)
- **Context:** The entry-card feature added raw-SQL tables, a view and stored procedures created at runtime, and a few repositories use SQL text. Two ways of defining the schema drift apart and need DDL rights on the app login.
- **Decision:** All data access goes through EF Core LINQ and EF migrations. Forbidden in `src/`: `FromSql*`, `SqlQuery*`, `ExecuteSql*`, ADO `DbCommand`, stored procedures, views, and `migrationBuilder.Sql` in new migrations. Allowed: SQL fragments that are part of the EF model configuration (`HasDefaultValueSql`, `HasCheckConstraint`, `HasFilter`) and built-in functions mapped with `HasDbFunction`. The only runtime exception is the `BACKUP DATABASE` command in `DatabaseBackupService`, which EF cannot express. Migrations pushed before this decision stay unchanged. An architecture test enforces it (R6.14).
- **Consequences:** R6.1 (entry cards), R6.12 (database clock) and R6.13 (row lock) remove the existing SQL. Existing entry-card data is test data and is not preserved.
- **Amendment (Osama, 2026-11-18, R6.8):** a read-only keyless entity may map a SQL Server *system* catalog view with `ToView` (EF model configuration, no SQL text, never created by migrations). First use: `DatabaseFileRow` → `sys.database_files` for the database size check. Creating our own views stays forbidden.

---

### ADR-026 — Optimistic concurrency instead of the row lock
- **Status:** Accepted (Osama, 2026-11-18); in effect since R6.13
- **Context:** ADR-005 serialises check-ins with `UPDLOCK, ROWLOCK`, which needs SQL text (ADR-025).
- **Decision:** `Beneficiaries.RowVersion` is the concurrency token. Every grant updates `LastGrantedEntryUtc` and every gift issue updates the new `LastGiftIssuedUtc`, so two desks writing the same holder always conflict. The use case catches `DbUpdateConcurrencyException`, discards the unit of work and runs again from the start, at most 3 times; the retry sees the winner's write and is denied by the normal rules. After the last try it returns `General.ConcurrencyConflict`.
- **Consequences:** No lock waits and no SQL. A losing desk does a second short round trip. The existing parallel check-in integration test stays the guard and must pass unchanged. DATABASE.md §4 is rewritten when R6.13 ships.

---

### ADR-027 — One least-privilege SQL login for the desks; migrations with the server administrator
- **Status:** Proposed (R6.5, 2026-11-20; Q-R6: workgroup, at most 4 desks)
- **Context:** The server setup stored a Windows-authentication connection for every client. In a workgroup the server does not know the desks' Windows accounts, so desks needed matching local accounts. The documented `ParkGateAppUser` / `ParkGateDeployUser` logins were never created by any script, and the firewall rules were open on every network profile.
- **Decision:** `Setup-ProductionDatabase.ps1` creates one SQL login, `parkgate_app`, shared by every desk, the server and the Sync Agent: `db_datareader`, `db_datawriter`, `db_backupoperator` (the admin "backup now"), never `db_owner` or `db_ddladmin`. The password is generated (letters and digits, no look-alikes), shown once, and stored only DPAPI-protected in `connection.dat`; `CHECK_EXPIRATION = OFF` so an expiry cannot stop every desk at once. Migrations run with the server administrator's Windows account, so there is no second SQL password to keep (the plan proposed a separate migration login). The firewall rules allow private and domain networks only.
- **Consequences:** A stolen desk password can read and change data but cannot drop or alter tables. Who did what is still traced by ParkGate users and the audit trail, not by the SQL login. Mixed Mode must be on (DEPLOYMENT.md 2.1); the script stops with an explanation if it is not. Re-running the script never changes the password; `-ResetAppPassword` does, and then every desk needs the new one.

---

### ADR-028 — Signed QR tokens for entry cards and gift vouchers (F1, F5)
- **Status:** Accepted (as built; supersedes ADR-013)
- **Context:** ADR-013 planned an opaque random token with only its hash stored. F1 was built differently and the desk must verify a scan fast, offline from the cloud, without trusting the printed text.
- **Decision:** A QR is 84 bytes written as 203 decimal digits (Numeric QR mode, immune to the keyboard layout of a USB wedge scanner): format version, signing key id, a random 128-bit card id (never a database id), the expiry as days since 2025-01-01, and an ECDSA P-256 / SHA-256 signature over a purpose context (`ParkGate.EntryCard/v1`, and a separate context for gift vouchers, ADR-020) plus the body. Keys live in `QrSigningKeys` with an id, so they can be rotated. The database keeps the card id; revocation sets `EntryCards.RevokedAtUtc`, and a reprint issues a new card id.
- **Consequences:** No personal data in the QR. A copy of the database alone cannot forge a QR (the private key is needed), and a scan is checked by signature, then expiry, then revocation. A signature from one purpose is useless for the other.

---

### ADR-029 — The sync outbox is immutable and ordered by a database sequence
- **Status:** Accepted (as built in R2.1 and R2.2)
- **Context:** The Sync Agent re-encrypted an outbox payload after every failed push, because it wrote the encrypted text back to the tracked row (R2.1). The deduplicator picked the newest change of an entity by `CreatedAtUtc` stamped from each desk's own clock, so a desk with a clock behind could make an older write win (R2.2).
- **Decision:** `SyncOutbox.PayloadJson` is written once and sent exactly as stored; nothing updates it. Each row gets `Sequence bigint IDENTITY` from the database; ordering and "last write wins" use `Sequence`, never a client clock. `CreatedAtUtc` stays, with a `SYSUTCDATETIME()` default, for display only.
- **Consequences:** A retry after a failure sends byte-identical data. Desk clock skew cannot reorder changes. The cloud applies batches in `Sequence` order (ADR-018, ADR-021).

---

### ADR-030 — Entry-card tables are ordinary EF entities under migrations
- **Status:** Accepted (Osama, 2026-11-18, R6.1)
- **Context:** `QrSigningKeys`, `EntryCards` and `CardScanLog`, a view and three stored procedures were defined twice (a SQL script and a string in the client) and created by the client at startup, against ADR-011, needing DDL rights on the app login.
- **Decision:** The three tables are EF entities with configurations and a migration (`AdoptEntryCards`); the view and procedures are gone and their logic is LINQ in repositories (ADR-025). The client never changes the schema.
- **Consequences:** One schema definition. The app login needs no DDL rights, which made ADR-027 possible. Entry-card rows created before R6.1 were test data and were not kept.

---

### ADR-031 — Migrations run from a server script, not from the installer
- **Status:** Proposed (Osama asked for it, 2026-12-01)
- **Context:** The 1.2.0 installer applied migrations through `Setup-ProductionDatabase.ps1`. On the production upgrade from 1.0.0, `AdoptEntryCards` failed because 1.0.0 had created `CardScanLog`, `EntryCards`, `QrSigningKeys`, a view and three procedures itself (ADR-030). The dev databases had been cleaned by hand in S35, so no test caught it.
- **Decision:** The installer only copies files. `scripts/Update-Database.ps1`, run by hand as Administrator, backs up the database, moves the 1.0.0 entry-card objects to schema `legacy_v100` when `AdoptEntryCards` is not applied (nothing is deleted), applies the bundle and lists the result. `Setup-ProductionDatabase.ps1` no longer migrates; it checks that the database is migrated first.
- **Consequences:** An upgrade is two scripts after the installer. Old QR entry cards stay readable in `legacy_v100` but are not valid in 1.2.0 and must be issued again. Tested on LocalDB with a database built to `RequeueGiftAndPolicyOutbox` plus the original `001_EntryCards.sql` and rows: failure reproduced, script fixed it, second run changed nothing.

---

### ADR-032 — Entry-card QR shortened to 40 digits
- **Status:** Accepted (Osama, 2026-12-02; changes the entry-card part of ADR-028)
- **Context:** A USB wedge scanner types the 203-digit signed QR one key at a time. On the desks the scan took too long, though the same scanner is fast with other systems. The signature is most of the length (64 of 84 bytes), and every desk is online and checks the database on each scan anyway.
- **Decision:** New entry cards print format 2: the digit `2` followed by the random 128-bit card id as 39 zero-padded digits, 40 digits in all (`ShortCardToken`). The scan finds the card by id, then checks that the key it was issued with is still trusted (`EntryCards.KeyId`), the stored expiry (`EntryCards.ExpiresOn`), revocation and the organization permit. Only the issuing station can still issue, because issue needs the signing key. Old 203-digit cards are still accepted with their signature. Gift vouchers kept the signed format until ADR-033. No schema change.
- **Consequences:** The QR is five times shorter and the image much less dense (version 2 instead of 7), so scans are fast. Forging a card needs a 128-bit random id that exists in the database, which cannot be guessed; a database copy alone could now print a card, which the signature used to prevent. Copying a printed card is unchanged (handled by re-entry rules and re-issue).

---

### ADR-033 — Gift voucher QR shortened to 40 digits
- **Status:** Accepted (Osama, 2026-12-02; changes the gift part of ADR-028)
- **Context:** The games desk scans gift vouchers with the same wedge scanners, and the 203-digit QR was as slow there as the entry card was (ADR-032).
- **Decision:** New vouchers print the digit `3` followed by the random 128-bit voucher token, 40 digits (`ShortCardToken` with `QrPurpose.GiftVoucher`). The entry card keeps the digit `2`, so neither QR is accepted as the other. Redeeming finds the voucher by token, checks that the key it was issued with is still trusted (`GiftVouchers.KeyId`), then status and the issue day as before. Old 203-digit vouchers are still redeemed with their signature. No schema change.
- **Consequences:** Same trade-off as ADR-032: an unguessable token checked in the database replaces the signature. A voucher is valid on its issue day only and redeemed once, so a copied voucher can be used at most once.

---

### ADR-034 — The workstation decides the screen; administration only from the office
- **Status:** Accepted (Osama, 2026-12-02); implemented in phase F11 (T11.1-T11.8, 2026-12-02, branch `phase/f11-workstation-roles`)
- **Context:** Entry staff hold a custody of entry cards and games staff a custody of game tickets, and redeeming a gift at the entry desk would slow the entry queue; the client would blame the system. In an earlier system at another institution, a manager left a personal session open on a cashier machine: sales data was exposed and staff could change settings in the manager's name.
- **Decision:** A permission is granted only when the role has it **and** the workstation type allows it. Types: entry desk (check-in, gift issue), games-ticket desk (gift redemption), office (everything else). Gift redemption never happens at an entry desk, whatever the role or settings. On desks every supervisor action asks for the supervisor's password at that moment. Workstation types change only from the office; the first office is the first-run admin's machine and a lost one is replaced by IT on the server. The office locks after 5 minutes idle and asks the user's password again before user, settings and workstation changes. Admins and supervisors may log in on a desk to cover for an operator and then work as an operator.
- **Consequences:** A forgotten session on a desk gives nothing beyond an operator's rights. Supervisors go to the office for reports and visitor management. Roles stay three; no per-user permission table. A shared password is still outside what the system can stop.

---

<!-- Template for new ADRs:
### ADR-0XX — Title
- **Status:** Proposed | Accepted | Superseded by ADR-0YY
- **Context:**
- **Decision:**
- **Consequences:**
-->
