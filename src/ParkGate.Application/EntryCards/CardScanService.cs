using ParkGate.Application.Common;
using ParkGate.Application.Ports.EntryCards;
using ParkGate.Domain.EntryCards;

namespace ParkGate.Application.EntryCards;

/// <summary>
/// خطوات التحقق عند المسح:
///   1) التوقيع (بدون قاعدة بيانات) ← يرفض المزور والمعدّل فوراً
///   2) تاريخ الانتهاء الموقّع داخل الرمز
///   3) قاعدة البيانات: موجودة؟ غير ملغاة؟ تصريح الجهة فعّال؟
/// عند القبول يُمرَّر BeneficiaryId لمنطق تسجيل الدخول الحالي (قاعدة منع إعادة الدخول خلال المدة المحددة).
/// كل محاولة — مقبولة أو مرفوضة — تُسجَّل في CardScanLog.
/// </summary>
public sealed class CardScanService : ICardScanService
{
    private const int RawPrefixLength = 32;

    private readonly QrTokenVerifier _verifier;
    private readonly IEntryCardRepository _cards;
    private readonly ICardScanLog _log;
    private readonly ParkClock _parkClock;
    private readonly GateStation _station;

    public CardScanService(QrTokenVerifier verifier, IEntryCardRepository cards, ICardScanLog log,
        ParkClock parkClock, GateStation station)
    {
        _verifier = verifier;
        _cards = cards;
        _log = log;
        _parkClock = parkClock;
        _station = station;
    }

    public async Task<CardScanResult> ScanAsync(string? scannedText, CancellationToken ct = default)
    {
        Guid? cardId;
        CardScanResult result;
        if (ShortCardToken.TryDecode(scannedText, out var shortCardId))
        {
            // ADR-032: the short QR has no signature or expiry; the database holds both checks.
            cardId = shortCardId;
            result = await CheckCardAsync(shortCardId, expiresOn: null, ct);
        }
        else
        {
            var verified = _verifier.Verify(scannedText);
            cardId = verified.Token?.CardId;
            result = verified.Status switch
            {
                QrVerifyStatus.Valid => await CheckCardAsync(verified.Token!.CardId, verified.Token.ExpiresOn, ct),
                QrVerifyStatus.UnknownKey => new(CardScanStatus.UnknownKey, null),
                QrVerifyStatus.InvalidSignature => new(CardScanStatus.InvalidSignature, null),
                _ => new(CardScanStatus.Unreadable, null),
            };
        }

        string? rawPrefix = result.IsAccepted ? null : Truncate(scannedText?.Trim());
        await _log.WriteAsync(new CardScanLogEntry(_station.Name, result.Status, cardId, rawPrefix), ct);

        return result;
    }

    /// <param name="expiresOn">The signed expiry of the long QR; null for the short QR, which uses the stored one.</param>
    private async Task<CardScanResult> CheckCardAsync(Guid cardId, DateOnly? expiresOn, CancellationToken ct)
    {
        var today = await _parkClock.GetBusinessDateAsync(ct);
        if (expiresOn < today)
        {
            return new(CardScanStatus.Expired, null);
        }

        var card = await _cards.FindAsync(cardId, ct);
        if (card is null)
        {
            return new(CardScanStatus.NotFound, null);
        }

        if (expiresOn is null)
        {
            if (!_verifier.IsTrustedKey(card.KeyId))
            {
                return new(CardScanStatus.UnknownKey, null);
            }

            if (card.ExpiresOn < today)
            {
                return new(CardScanStatus.Expired, null);
            }
        }

        if (card.IsRevoked)
        {
            return new(CardScanStatus.Revoked, card.BeneficiaryId);
        }

        if (!card.PermitActive)
        {
            return new(CardScanStatus.PermitSuspended, card.BeneficiaryId);
        }

        return new(CardScanStatus.Accepted, card.BeneficiaryId);
    }

    private static string? Truncate(string? s)
    {
        if (s is null)
        {
            return null;
        }

        return s.Length <= RawPrefixLength ? s : s[..RawPrefixLength];
    }
}
