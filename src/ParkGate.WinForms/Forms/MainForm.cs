using System.Drawing;
using System.Windows.Forms;
using Microsoft.Extensions.Logging;
using ParkGate.Application.Auth.Services;
using ParkGate.Application.Maintenance.Services;
using ParkGate.Application.Ports.Persistence;
using ParkGate.Application.Security;
using ParkGate.Application.Settings.Services;
using ParkGate.Application.Sync;
using ParkGate.Domain.Enums;
using ParkGate.WinForms.Common;
using ParkGate.WinForms.Resources;
using ParkGate.WinForms.Services;

namespace ParkGate.WinForms.Forms;

public partial class MainForm : RtlFormBase
{
    private static readonly Color ConnectedColor = Theme.Success;
    private static readonly Color DisconnectedColor = Theme.Danger;

    /// <summary>The agent beats every minute; three missed beats means it is not running.</summary>
    private static readonly TimeSpan AgentStaleAfter = TimeSpan.FromMinutes(3);

    private readonly ICurrentUser _currentUser;
    private readonly ICurrentUserSession _currentUserSession;
    private readonly ICurrentWorkstation _currentWorkstation;
    private readonly IAuthService _authService;
    private readonly ISettingsService _settingsService;
    private readonly IUnitOfWorkFactory _uowFactory;
    private readonly IFormFactory _formFactory;
    private readonly INotifyService _notifyService;
    private readonly ILogger<MainForm> _logger;
    private readonly IDatabaseBackupService _databaseBackupService;
    private readonly ISyncStatusService _syncStatusService;
    private readonly IDatabaseSizeService _databaseSizeService;
    private readonly IdleMonitor _idleMonitor;

    private TimeSpan _serverUtcOffset = TimeSpan.Zero;
    private string? _parkTimeZoneId = "Libya Standard Time";
    private bool _isLoggingOut;

    public MainForm(
        ICurrentUser currentUser,
        ICurrentUserSession currentUserSession,
        ICurrentWorkstation currentWorkstation,
        IAuthService authService,
        ISettingsService settingsService,
        IUnitOfWorkFactory uowFactory,
        IFormFactory formFactory,
        INotifyService notifyService,
        ILogger<MainForm> logger,
        IDatabaseBackupService databaseBackupService,
        ISyncStatusService syncStatusService,
        IDatabaseSizeService databaseSizeService,
        TimeProvider timeProvider)
    {
        InitializeComponent();

        _currentUser = currentUser ?? throw new ArgumentNullException(nameof(currentUser));
        _currentUserSession = currentUserSession ?? throw new ArgumentNullException(nameof(currentUserSession));
        _currentWorkstation = currentWorkstation ?? throw new ArgumentNullException(nameof(currentWorkstation));
        _authService = authService ?? throw new ArgumentNullException(nameof(authService));
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        _uowFactory = uowFactory ?? throw new ArgumentNullException(nameof(uowFactory));
        _formFactory = formFactory ?? throw new ArgumentNullException(nameof(formFactory));
        _notifyService = notifyService ?? throw new ArgumentNullException(nameof(notifyService));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _databaseBackupService = databaseBackupService ?? throw new ArgumentNullException(nameof(databaseBackupService));
        _syncStatusService = syncStatusService ?? throw new ArgumentNullException(nameof(syncStatusService));
        _databaseSizeService = databaseSizeService ?? throw new ArgumentNullException(nameof(databaseSizeService));
        _idleMonitor = new IdleMonitor(timeProvider ?? throw new ArgumentNullException(nameof(timeProvider)));

        InitializeFormText();
        ApplyCurrentUser();
        ApplyPermissions();
        WireEvents();
    }

    private void InitializeFormText()
    {
        Text = Strings.App_Title;

        // Menu items
        _menuFile.Text = Strings.Menu_File;
        _menuChangePassword.Text = Strings.Menu_ChangePassword;
        _menuLogout.Text = Strings.Menu_Logout;
        _menuExit.Text = Strings.Menu_Exit;

        _menuOperations.Text = Strings.Menu_Operations;
        _menuCheckIn.Text = Strings.Menu_CheckIn;
        _menuGiftRedemption.Text = Strings.Menu_GiftRedemption;

        _menuManagement.Text = Strings.Menu_Management;
        _menuBeneficiaries.Text = Strings.Menu_Beneficiaries;
        _menuOrganizations.Text = Strings.Menu_Organizations;
        _menuCardPatterns.Text = Strings.Menu_CardPatterns;
        _menuAgeCategories.Text = Strings.Menu_AgeCategories;
        _menuUsers.Text = Strings.Menu_Users;
        _menuWorkstations.Text = Strings.Menu_Workstations;
        _menuSettings.Text = Strings.Menu_Settings;
        _menuBackupNow.Text = Strings.Menu_BackupNow;

        _menuReports.Text = Strings.Menu_Reports;
        _menuDailyReport.Text = Strings.Menu_DailyReport;
        _menuOrgStatistics.Text = Strings.Menu_OrgStatistics;
        _menuGiftReceiptsReport.Text = Strings.Menu_GiftReceiptsReport;
        _menuAuditLog.Text = Strings.Menu_AuditLog;

        _menuHelp.Text = Strings.Menu_Help;
        _menuAbout.Text = Strings.Menu_About;

        // Default status labels
        _statusConnection.Text = Strings.Status_Connected;
        _statusConnection.ForeColor = ConnectedColor;
    }

    public void ApplyCurrentUser()
    {
        var fullName = _currentUser.FullName ?? _currentUser.UserName ?? "-";
        var roleName = GetRoleArabicName(_currentUser.Role);
        _statusUser.Text = string.Format(Strings.Status_User, fullName, roleName);

        var wsName = _currentWorkstation.DisplayName ?? _currentWorkstation.MachineName ?? Environment.MachineName;
        _statusWorkstation.Text = string.Format(Strings.Status_Workstation, wsName);
    }

    public void ApplyPermissions()
    {
        // Operations
        _menuOperations.Visible = _currentUser.HasAny(Permission.CheckIn, Permission.RedeemGift);
        _menuCheckIn.Visible = _currentUser.Has(Permission.CheckIn);
        _menuGiftRedemption.Visible = _currentUser.Has(Permission.RedeemGift);

        // Management sub-items
        var canManageBeneficiaries = _currentUser.HasAny(Permission.EditBeneficiary, Permission.ChangeBeneficiaryStatus);
        var canManageOrganizations = _currentUser.Has(Permission.ManageOrganizations);
        var canManageAgeCategories = _currentUser.Has(Permission.ManageAgeCategories);
        var canManageUsers = _currentUser.Has(Permission.ManageUsers);
        var canManageWorkstations = _currentUser.Has(Permission.ManageWorkstations);
        var canManageSettings = _currentUser.Has(Permission.ManageSettings);

        _menuBeneficiaries.Visible = canManageBeneficiaries;
        _menuOrganizations.Visible = canManageOrganizations;
        var canManageCardPatterns = _currentUser.Has(Permission.ManageCardPatterns);
        _menuCardPatterns.Visible = canManageCardPatterns;
        _menuAgeCategories.Visible = canManageAgeCategories;
        _menuUsers.Visible = canManageUsers;
        _menuWorkstations.Visible = canManageWorkstations;
        _menuSettings.Visible = canManageSettings;

        var canBackup = _currentUser.Has(Permission.TriggerBackup);
        _menuBackupNow.Visible = canBackup;

        _menuManagement.Visible = canManageBeneficiaries ||
                                  canManageOrganizations ||
                                  canManageCardPatterns ||
                                  canManageAgeCategories ||
                                  canManageUsers ||
                                  canManageWorkstations ||
                                  canManageSettings ||
                                  canBackup;

        // Reports sub-items
        var canViewReports = _currentUser.Has(Permission.ViewReports);
        _menuDailyReport.Visible = canViewReports;
        _menuOrgStatistics.Visible = canViewReports;
        _menuGiftReceiptsReport.Visible = canViewReports;
        var canViewAudit = _currentUser.Has(Permission.ViewAuditLog);
        _menuAuditLog.Visible = canViewAudit;
        _menuReports.Visible = canViewReports || canViewAudit;

        // ADR-034: a games-ticket desk shows only redemption, so only the File menu (password, log out) remains.
        if (_currentWorkstation.Type == WorkstationType.GamesDesk)
        {
            _menuOperations.Visible = false;
            _menuHelp.Visible = false;
        }

        _beneficiariesControl?.ApplyPermissions();
    }

    /// <summary>The first screen after login, decided by what the workstation allows (ADR-034).</summary>
    public enum StartScreen
    {
        Welcome,
        CheckInDesk,
        GiftRedemption
    }

    internal StartScreen ChooseStartScreen()
    {
        if (_currentUser.Has(Permission.CheckIn))
        {
            return StartScreen.CheckInDesk;
        }

        return _currentUser.Has(Permission.RedeemGift) ? StartScreen.GiftRedemption : StartScreen.Welcome;
    }

    private static string GetRoleArabicName(UserRole? role) => role switch
    {
        UserRole.Admin => Strings.Role_Admin,
        UserRole.Supervisor => Strings.Role_Supervisor,
        UserRole.Operator => Strings.Role_Operator,
        _ => Strings.Role_Unknown
    };

    private void WireEvents()
    {
        Load += async (_, _) => await OnMainFormLoadedAsync();
        FormClosing += OnMainFormClosing;

        _clockTimer.Tick += (_, _) => UpdateLiveClockDisplay();
        _syncTimer.Tick += async (_, _) => await SyncServerTimeAsync();
        _idleTimer.Tick += async (_, _) => await LockIfIdleAsync();
        FormClosed += (_, _) => System.Windows.Forms.Application.RemoveMessageFilter(_idleMonitor);

        // Menu click handlers
        _menuChangePassword.Click += OnChangePasswordClicked;
        _menuLogout.Click += async (_, _) => await OnLogoutClickedAsync();
        _menuExit.Click += (_, _) => Close();

        _menuCheckIn.Click += (_, _) => ShowCheckInDesk();
        _menuGiftRedemption.Click += (_, _) => ShowGiftRedeem();
        _menuBeneficiaries.Click += (_, _) => ShowBeneficiaries();
        _menuOrganizations.Click += (_, _) => ShowOrganizations();
        _menuCardPatterns.Click += (_, _) => ShowCardPatterns();
        _menuAgeCategories.Click += (_, _) => ShowAgeCategories();
        _menuUsers.Click += (_, _) => ShowUsers();
        _menuWorkstations.Click += (_, _) => ShowWorkstations();
        _menuSettings.Click += (_, _) => ShowSettings();
        _menuBackupNow.Click += async (_, _) => await OnBackupNowClickedAsync();
        _menuDailyReport.Click += (_, _) => ShowReports(0);
        _menuOrgStatistics.Click += (_, _) => ShowReports(2);
        _menuGiftReceiptsReport.Click += (_, _) => ShowGiftReceiptsReport();
        _menuAuditLog.Click += (_, _) => ShowAuditLog();

        _menuAbout.Click += OnAboutClicked;
    }

    private Controls.CheckInDeskControl? _checkInDeskControl;
    private Controls.BeneficiariesControl? _beneficiariesControl;
    private Controls.ReportsControl? _reportsControl;
    private Controls.GiftRedeemControl? _giftRedeemControl;

    public void ShowCheckInDesk()
    {
        if (!_currentUser.Has(Permission.CheckIn))
        {
            return;
        }

        if (_checkInDeskControl == null)
        {
            _checkInDeskControl = _formFactory.CreateControl<Controls.CheckInDeskControl>();

            _checkInDeskControl.Dock = DockStyle.Fill;
            _mainContainer.Controls.Add(_checkInDeskControl);
        }

        _welcomeCard.Visible = false;
        if (_beneficiariesControl != null)
        {
            _beneficiariesControl.Visible = false;
        }
        if (_reportsControl != null)
        {
            _reportsControl.Visible = false;
        }
        if (_giftRedeemControl != null)
        {
            _giftRedeemControl.Visible = false;
        }

        _checkInDeskControl.Visible = true;
        _checkInDeskControl.BringToFront();
        _checkInDeskControl.FocusCardNumberBox();
    }

    public void ShowCheckInDeskWithCard(string cardNumber)
    {
        ShowCheckInDesk();
        if (_checkInDeskControl != null && !string.IsNullOrWhiteSpace(cardNumber))
        {
            _checkInDeskControl.SetCardNumber(cardNumber);
            _ = _checkInDeskControl.SearchCardAsync();
        }
    }

    public void ShowBeneficiaries(string? initialSearchTerm = null)
    {
        if (_beneficiariesControl == null)
        {
            _beneficiariesControl = _formFactory.CreateControl<Controls.BeneficiariesControl>();

            _beneficiariesControl.Dock = DockStyle.Fill;
            _beneficiariesControl.RequestCheckIn += (_, card) => ShowCheckInDeskWithCard(card);
            _mainContainer.Controls.Add(_beneficiariesControl);
        }

        _welcomeCard.Visible = false;
        if (_checkInDeskControl != null)
        {
            _checkInDeskControl.Visible = false;
        }
        if (_reportsControl != null)
        {
            _reportsControl.Visible = false;
        }
        if (_giftRedeemControl != null)
        {
            _giftRedeemControl.Visible = false;
        }

        _beneficiariesControl.Visible = true;
        _beneficiariesControl.BringToFront();
        _beneficiariesControl.ApplyPermissions();

        if (!string.IsNullOrWhiteSpace(initialSearchTerm))
        {
            _beneficiariesControl.SetSearchQuery(initialSearchTerm);
            _ = _beneficiariesControl.PerformSearchAsync();
        }
        else
        {
            _ = _beneficiariesControl.EnsureLoadedAsync();
            _beneficiariesControl.FocusSearchBox();
        }
    }

    public void ShowGiftRedeem()
    {
        if (!_currentUser.Has(Permission.RedeemGift))
        {
            return;
        }

        if (_giftRedeemControl == null)
        {
            _giftRedeemControl = _formFactory.CreateControl<Controls.GiftRedeemControl>();

            _giftRedeemControl.Dock = DockStyle.Fill;
            _mainContainer.Controls.Add(_giftRedeemControl);
        }

        _welcomeCard.Visible = false;
        if (_checkInDeskControl != null)
        {
            _checkInDeskControl.Visible = false;
        }
        if (_beneficiariesControl != null)
        {
            _beneficiariesControl.Visible = false;
        }
        if (_reportsControl != null)
        {
            _reportsControl.Visible = false;
        }

        _giftRedeemControl.Visible = true;
        _giftRedeemControl.BringToFront();
        _ = _giftRedeemControl.OnControlShownAsync();
        _giftRedeemControl.FocusScanBox();
    }

    public void ShowReports(int tabIndex = 0)
    {
        if (!_currentUser.Has(Permission.ViewReports))
        {
            return;
        }

        if (_reportsControl == null)
        {
            _reportsControl = _formFactory.CreateControl<Controls.ReportsControl>();

            _reportsControl.Dock = DockStyle.Fill;
            _mainContainer.Controls.Add(_reportsControl);
        }

        _welcomeCard.Visible = false;
        if (_checkInDeskControl != null)
        {
            _checkInDeskControl.Visible = false;
        }
        if (_beneficiariesControl != null)
        {
            _beneficiariesControl.Visible = false;
        }
        if (_giftRedeemControl != null)
        {
            _giftRedeemControl.Visible = false;
        }

        _reportsControl.Visible = true;
        _reportsControl.BringToFront();
        _reportsControl.SelectReportTab(tabIndex);
    }

    private void WarnIfCairoNotInstalled()
    {
        var warning = FontInstallWarning.ForThisProcess;
        if (!warning.IsMissing)
        {
            return;
        }

        _logger.LogWarning("Cairo is not installed for GDI+; designer fonts fall back to the default font. Install it with the installer or scripts/install-cairo-font.ps1.");
        if (warning.ShouldNotify(_currentUser.IsInRole(UserRole.Admin)))
        {
            _notifyService.Warning(Strings.Msg_CairoNotInstalled, Strings.Title_Warning);
        }
    }

    private async Task OnMainFormLoadedAsync()
    {
        try
        {
            var settings = await _settingsService.GetSettingsAsync();
            _parkTimeZoneId = settings.TimeZoneId;
            if (!string.IsNullOrWhiteSpace(settings.ParkName))
            {
                _lblWelcomeParkName.Text = settings.ParkName;
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to load application settings for park time zone.");
        }

        await SyncServerTimeAsync();
        UpdateLiveClockDisplay();
        WarnIfCairoNotInstalled();

        _clockTimer.Start();
        _syncTimer.Start();
        System.Windows.Forms.Application.AddMessageFilter(_idleMonitor);
        _idleMonitor.Reset();
        _idleTimer.Start();

        switch (ChooseStartScreen())
        {
            case StartScreen.CheckInDesk:
                ShowCheckInDesk();
                break;
            case StartScreen.GiftRedemption:
                ShowGiftRedeem();
                break;
        }
    }

    private async Task SyncServerTimeAsync()
    {
        try
        {
            await using var uow = _uowFactory.Create();
            var dbUtcNow = await uow.GetDbUtcNowAsync();
            _serverUtcOffset = dbUtcNow - DateTime.UtcNow;

            SetConnectionState(true);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to synchronize server time with database.");
            SetConnectionState(false);
            return;
        }

        await RefreshSyncStatusAsync();
    }

    /// <summary>
    /// Admin-only status line (R2.5): outbox rows that gave up are otherwise invisible. Hidden for other roles
    /// and when the sync agent has never reported, so sites that do not use cloud sync see nothing.
    /// </summary>
    private async Task RefreshSyncStatusAsync()
    {
        if (!(_currentUser.Has(Permission.ManageSettings)))
        {
            _statusSync.Visible = false;
            return;
        }

        try
        {
            var result = await _syncStatusService.GetAsync();
            if (result.IsFailure || result.Value.LastHeartbeatUtc is null)
            {
                _statusSync.Visible = false;
                return;
            }

            var status = result.Value;
            var heartbeatAge = DateTime.UtcNow + _serverUtcOffset - status.LastHeartbeatUtc.Value;

            if (heartbeatAge > AgentStaleAfter)
            {
                ShowSyncStatus(Strings.Status_Sync_AgentStopped, DisconnectedColor);
            }
            else if (status.FailedCount > 0)
            {
                ShowSyncStatus(string.Format(Strings.Status_Sync_Failed, status.FailedCount), DisconnectedColor);
            }
            else
            {
                ShowSyncStatus(string.Format(Strings.Status_Sync_Ok, status.PendingCount), ConnectedColor);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to read sync status.");
            _statusSync.Visible = false;
        }
    }

    private void ShowSyncStatus(string text, Color color)
    {
        _statusSync.Text = text;
        _statusSync.ForeColor = color;
        _statusSync.Visible = true;
    }

    private void SetConnectionState(bool connected)
    {
        if (connected)
        {
            _statusConnection.Text = Strings.Status_Connected;
            _statusConnection.ForeColor = ConnectedColor;
        }
        else
        {
            _statusConnection.Text = Strings.Status_Disconnected;
            _statusConnection.ForeColor = DisconnectedColor;
        }
    }

    private void UpdateLiveClockDisplay()
    {
        var serverUtc = DateTime.UtcNow + _serverUtcOffset;
        var parkLocal = DateTimeDisplayHelper.ToParkLocalTime(serverUtc, _parkTimeZoneId);
        var formatted = DateTimeDisplayHelper.FormatDateTime(parkLocal);

        _statusServerTime.Text = string.Format(Strings.Status_ServerTime, formatted);
    }

    private void OnChangePasswordClicked(object? sender, EventArgs e)
    {
        if (_currentUser.UserId == null)
        {
            return;
        }

        var changeForm = _formFactory.Create<ChangePasswordForm>();
        changeForm.SetContext(_currentUser.UserId.Value, isMandatoryChange: false);
        changeForm.ShowDialog(this);
    }

    private async Task OnLogoutClickedAsync()
    {
        var confirm = _notifyService.Confirm(Strings.Msg_ConfirmLogout, Strings.Title_Logout);

        if (!confirm)
        {
            return;
        }

        _logger.LogInformation("User {UserName} initiated logout.", _currentUser.UserName);
        SignOutAndShowLogin();
    }

    /// <summary>
    /// FR-AUTH-06 / R5.10: after <c>Security.AutoLockMinutes</c> without keyboard or mouse input the desk signs out
    /// and shows the login. It waits while a dialog is open, so a half-finished task (a supervisor approval, a
    /// registration dialog) is never thrown away under the user.
    /// </summary>
    /// <summary>ADR-034 rule 4: the office locks after 5 idle minutes whatever the setting; desks follow the setting.</summary>
    internal const int OfficeIdleLockMinutes = 5;

    internal static int IdleLockMinutes(WorkstationType? workstationType, int settingMinutes) =>
        workstationType == WorkstationType.Office ? OfficeIdleLockMinutes : settingMinutes;

    private async Task LockIfIdleAsync()
    {
        if (_isLoggingOut || !Visible)
        {
            return;
        }

        int minutes;
        try
        {
            minutes = IdleLockMinutes(_currentWorkstation.Type, (await _settingsService.GetSettingsAsync()).AutoLockMinutes);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not read the auto-lock setting.");
            return;
        }

        if (!_idleMonitor.IsIdle(minutes) || IsAnotherWindowOpen())
        {
            return;
        }

        _logger.LogInformation("Auto-lock after {Minutes} idle minutes for {UserName}.", minutes, _currentUser.UserName);
        SignOutAndShowLogin();
    }

    private bool IsAnotherWindowOpen() =>
        System.Windows.Forms.Application.OpenForms.Cast<Form>().Any(f => !ReferenceEquals(f, this) && f.Visible);

    private void SignOutAndShowLogin()
    {
        _idleTimer.Stop();
        _authService.Logout();
        _currentUserSession.Clear();

        _isLoggingOut = true;
        Hide();

        var loginForm = _formFactory.Create<LoginForm>();
        var result = loginForm.ShowDialog();

        if (result == DialogResult.OK)
        {
            _isLoggingOut = false;
            ApplyCurrentUser();
            ApplyPermissions();
            Show();
            _idleMonitor.Reset();
            _idleTimer.Start();
        }
        else
        {
            Close();
        }
    }

    private void OnAboutClicked(object? sender, EventArgs e)
    {
        var message = $"{Strings.About_AppName}\n" +
                      $"{Strings.About_Description}\n\n" +
                      $"{Strings.About_Park}\n" +
                      $"{Strings.About_Vendor}\n" +
                      $"{Strings.About_Version}";

        _notifyService.Info(message, Strings.About_Title);
    }

    public void ShowOrganizations()
    {
        if (!_currentUser.Has(Permission.ManageOrganizations))
        {
            return;
        }

        var form = _formFactory.Create<OrganizationsForm>();
        using (form)
        {
            form.ShowDialog(this);
        }
    }

    public void ShowAgeCategories()
    {
        if (!_currentUser.Has(Permission.ManageAgeCategories))
        {
            return;
        }

        var form = _formFactory.Create<AgeCategoriesForm>();
        using (form)
        {
            form.ShowDialog(this);
        }
    }

    public void ShowUsers()
    {
        if (!_currentUser.Has(Permission.ManageUsers))
        {
            return;
        }

        var form = _formFactory.Create<UsersForm>();
        using (form)
        {
            form.ShowDialog(this);
        }
    }

    public void ShowWorkstations()
    {
        if (!_currentUser.Has(Permission.ManageWorkstations))
        {
            return;
        }

        var form = _formFactory.Create<WorkstationsForm>();
        using (form)
        {
            form.ShowDialog(this);
        }
    }

    public void ShowGiftReceiptsReport()
    {
        if (!_currentUser.Has(Permission.ViewReports))
        {
            return;
        }

        var form = _formFactory.Create<GiftReceiptsForm>();
        using (form)
        {
            form.ShowDialog(this);
        }
    }

    /// <summary>R5.20: the audit trail, for supervisors and admins.</summary>
    public void ShowCardPatterns()
    {
        if (!_currentUser.Has(Permission.ManageCardPatterns))
        {
            return;
        }

        using var form = _formFactory.Create<CardPatternsForm>();
        form.ShowDialog(this);
    }

    public void ShowAuditLog()
    {
        if (!_currentUser.Has(Permission.ViewAuditLog))
        {
            return;
        }

        using var form = _formFactory.Create<AuditLogForm>();
        form.ShowDialog(this);
    }

    public void ShowSettings()
    {
        if (!_currentUser.Has(Permission.ManageSettings))
        {
            return;
        }

        var form = _formFactory.Create<SettingsForm>();
        using (form)
        {
            form.ShowDialog(this);
        }
    }

    private void ShowNextPhaseNotice(string featureName)
    {
        var message = $"{featureName}:\n{Strings.Msg_FeatureInNextPhase}";
        _notifyService.Info(message, featureName);
    }

    private void OnMainFormClosing(object? sender, FormClosingEventArgs e)
    {
        if (_isLoggingOut)
        {
            return;
        }

        if (e.CloseReason == CloseReason.UserClosing)
        {
            var confirm = _notifyService.Confirm(Strings.Msg_ConfirmExit, Strings.Title_Exit);

            if (!confirm)
            {
                e.Cancel = true;
            }
        }
    }

    private async Task OnBackupNowClickedAsync()
    {
        if (!_currentUser.Has(Permission.TriggerBackup))
        {
            _notifyService.Error(Strings.Error_General_Forbidden);
            return;
        }

        if (!_notifyService.Confirm(Strings.Msg_ConfirmBackupNow, Strings.App_Title))
        {
            return;
        }

        var prevCursor = Cursor.Current;
        Cursor.Current = Cursors.WaitCursor;
        _menuBackupNow.Enabled = false;

        try
        {
            var result = await _databaseBackupService.BackupDatabaseAsync();
            if (result.IsSuccess)
            {
                var (sizeNote, nearLimit) = await DescribeDatabaseSizeAsync();
                var message = string.Format(Strings.Msg_BackupSuccess, result.Value) + sizeNote;
                if (nearLimit)
                {
                    _notifyService.Warning(message, Strings.App_Title);
                }
                else
                {
                    _notifyService.Info(message, Strings.App_Title);
                }
            }
            else
            {
                _notifyService.Error(string.Format(Strings.Msg_BackupFailed, result.Error.Message), Strings.App_Title);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error during database backup.");
            _notifyService.Error(string.Format(Strings.Msg_BackupFailed, UserMessages.Describe(ex)), Strings.App_Title);
        }
        finally
        {
            Cursor.Current = prevCursor;
            _menuBackupNow.Enabled = true;
        }
    }

    /// <summary>
    /// R6.8: the backup is the admin's routine stop, so its message also reports the size against the Express
    /// limit. Returns an empty note when the size cannot be read; the backup itself already succeeded.
    /// </summary>
    private async Task<(string Note, bool NearLimit)> DescribeDatabaseSizeAsync()
    {
        try
        {
            var size = await _databaseSizeService.GetAsync();
            if (size.IsFailure)
            {
                return (string.Empty, false);
            }

            const long bytesPerMb = 1024 * 1024;
            var usedMb = size.Value.DataBytes / bytesPerMb;
            var limitMb = size.Value.LimitBytes / bytesPerMb;
            var text = size.Value.IsNearLimit
                ? string.Format(Strings.Msg_DatabaseSizeNearLimit, usedMb, size.Value.PercentUsed, limitMb)
                : string.Format(Strings.Msg_DatabaseSize, usedMb, limitMb, size.Value.PercentUsed);
            return (Environment.NewLine + Environment.NewLine + text, size.Value.IsNearLimit);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not read the database size after a backup.");
            return (string.Empty, false);
        }
    }
}
