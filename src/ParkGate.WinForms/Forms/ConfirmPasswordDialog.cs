using ParkGate.Application.Auth.Services;
using ParkGate.WinForms.Common;
using ParkGate.WinForms.Resources;

namespace ParkGate.WinForms.Forms;

/// <summary>
/// Asks the signed-in user for their own password before a sensitive office change (ADR-034 rule 4) and keeps the
/// single-use confirmation token the use case needs.
/// </summary>
public partial class ConfirmPasswordDialog : RtlFormBase
{
    private readonly IAuthService _authService;

    /// <summary>The confirmation for one change; empty until the password was accepted.</summary>
    public string ConfirmationToken { get; private set; } = string.Empty;

    public ConfirmPasswordDialog(IAuthService authService)
    {
        InitializeComponent();

        _authService = authService ?? throw new ArgumentNullException(nameof(authService));

        Text = Strings.Title_ConfirmPassword;
        _lblHeader.Text = Strings.Title_ConfirmPassword;
        _lblPrompt.Text = Strings.Label_ConfirmOwnPassword;
        _lblPasswordPrompt.Text = Strings.Label_Password;
        _btnSave.Text = Strings.Btn_Confirm;
        _btnCancel.Text = Strings.Btn_Cancel;
        _lblError.ForeColor = Theme.Danger;
        _lblError.Text = string.Empty;

        _btnSave.Click += async (_, _) => await ConfirmAsync();
    }

    public async Task ConfirmAsync()
    {
        _lblError.Text = string.Empty;
        var password = _txtPassword.Text;
        if (string.IsNullOrEmpty(password))
        {
            _lblError.Text = Strings.Val_PasswordRequired;
            _txtPassword.Focus();
            return;
        }

        using (new BusyScope(this, _btnSave, _btnCancel, _txtPassword))
        {
            try
            {
                var result = await _authService.ConfirmCurrentUserAsync(password);
                if (result.IsFailure)
                {
                    _lblError.Text = ErrorMessages.GetMessage(result.Error);
                    _txtPassword.Clear();
                    return;
                }

                ConfirmationToken = result.Value;
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex)
            {
                _lblError.Text = UserMessages.LogAndDescribe(ex, "Confirm password");
            }
        }

        _txtPassword.Focus();
    }
}
