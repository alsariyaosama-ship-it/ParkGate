namespace ParkGate.WinForms.Services;

/// <summary>
/// Asks the signed-in user to type their password again before a sensitive office change (ADR-034 rule 4).
/// Returns the single-use confirmation token, or null when the user cancelled.
/// </summary>
public interface IPasswordConfirmer
{
    string? Confirm(IWin32Window owner);
}

/// <summary>Shows <see cref="Forms.ConfirmPasswordDialog"/>.</summary>
public sealed class PasswordConfirmer(IFormFactory formFactory) : IPasswordConfirmer
{
    public string? Confirm(IWin32Window owner)
    {
        using var dialog = formFactory.Create<Forms.ConfirmPasswordDialog>();
        return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.ConfirmationToken : null;
    }
}
