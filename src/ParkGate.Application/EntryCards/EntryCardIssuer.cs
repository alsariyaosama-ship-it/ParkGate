using ParkGate.Application.Common;
using ParkGate.Application.Ports.EntryCards;
using ParkGate.Application.Security;
using ParkGate.Domain.EntryCards;

namespace ParkGate.Application.EntryCards;

/// <summary>
/// إصدار (أو إعادة إصدار) بطاقة لمستفيد. الإصدار الجديد يلغي القديمة تلقائياً،
/// فأي نسخة مصورة من البطاقة السابقة تتوقف عن العمل.
/// </summary>
public sealed class EntryCardIssuer : IEntryCardIssuer
{
    private readonly QrTokenSigner _signer;
    private readonly IEntryCardRepository _cards;
    private readonly ParkClock _parkClock;
    private readonly EntryCardOptions _options;
    private readonly ICurrentUser _currentUser;

    public EntryCardIssuer(QrTokenSigner signer, IEntryCardRepository cards, ParkClock parkClock, EntryCardOptions options, ICurrentUser currentUser)
    {
        _signer = signer;
        _cards = cards;
        _parkClock = parkClock;
        _options = options;
        _currentUser = currentUser;
    }

    public async Task<Result<IssuedEntryCard>> IssueAsync(Guid beneficiaryId, DateOnly? expiresOn = null, CancellationToken ct = default)
    {
        // Issuing a card belongs to visitor management, which is done from the office (ADR-034).
        if (!_currentUser.Has(Permission.EditBeneficiary))
        {
            return Errors.General.Forbidden;
        }

        // Validity counts from the park business date on the database clock, not the desk clock (R3.10).
        var today = await _parkClock.GetBusinessDateAsync(ct);
        var expiry = expiresOn ?? today.AddDays(_options.ValidityDays);
        if (expiry < today)
        {
            throw new ArgumentOutOfRangeException(nameof(expiresOn), "تاريخ الانتهاء قبل اليوم.");
        }

        var cardId = QrTokenSigner.NewCardId();
        // The short QR (ADR-032); the signer still names the issuing key, which a scan checks is trusted.
        string qrText = ShortCardToken.Encode(cardId);

        await _cards.ReplaceActiveCardAsync(beneficiaryId, cardId, _signer.KeyId, expiry, ct);
        return new IssuedEntryCard(beneficiaryId, cardId, expiry, qrText);
    }
}
