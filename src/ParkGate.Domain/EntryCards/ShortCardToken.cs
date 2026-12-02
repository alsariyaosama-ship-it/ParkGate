using System.Globalization;
using System.Numerics;

namespace ParkGate.Domain.EntryCards;

/// <summary>
/// The short QR (ADR-032): one purpose digit, <c>2</c> for an entry card and <c>3</c> for a gift voucher (ADR-033),
/// followed by the random 128-bit id as 39 zero-padded decimal digits, 40 digits in all. One purpose is never read as the other. A wedge scanner types it five times faster than the 203-digit signed format 1.
/// The card id is unguessable and every scan is checked against the database (expiry, revocation, signing key),
/// so the signature is not needed on a desk that is always online.
/// </summary>
public static class ShortCardToken
{
    public const char VersionDigit = '2';
    public const char GiftVersionDigit = '3';

    private const int CardIdBytes = 16;

    private static readonly int CardIdDigits =
        (BigInteger.Pow(256, CardIdBytes) - 1).ToString(CultureInfo.InvariantCulture).Length;

    /// <summary>Length of the scanned text (40).</summary>
    public static readonly int DigitLength = 1 + CardIdDigits;

    public static string Encode(Guid cardId, QrPurpose purpose = QrPurpose.EntryCard)
    {
        Span<byte> bytes = stackalloc byte[CardIdBytes];
        cardId.TryWriteBytes(bytes, bigEndian: true, out _);
        var number = new BigInteger(bytes, isUnsigned: true, isBigEndian: true);
        return DigitFor(purpose) + number.ToString("D" + CardIdDigits, CultureInfo.InvariantCulture);
    }

    /// <summary>Accepts Latin and Arabic-Indic digits and ignores spaces and Enter at either end.</summary>
    public static bool TryDecode(string? text, out Guid cardId, QrPurpose purpose = QrPurpose.EntryCard)
    {
        cardId = Guid.Empty;
        if (!EntryCardQr.TryNormalizeDigits(text, out var digits)
            || digits.Length != DigitLength
            || digits[0] != DigitFor(purpose))
        {
            return false;
        }

        var number = BigInteger.Parse(digits.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture);
        if (number.GetByteCount(isUnsigned: true) > CardIdBytes)
        {
            return false;
        }

        Span<byte> bytes = stackalloc byte[CardIdBytes];
        int count = number.GetByteCount(isUnsigned: true);
        bytes.Clear();
        number.TryWriteBytes(bytes[(CardIdBytes - count)..], out _, isUnsigned: true, isBigEndian: true);
        cardId = new Guid(bytes, bigEndian: true);
        return true;
    }

    private static char DigitFor(QrPurpose purpose) => purpose switch
    {
        QrPurpose.EntryCard => VersionDigit,
        QrPurpose.GiftVoucher => GiftVersionDigit,
        _ => throw new ArgumentOutOfRangeException(nameof(purpose)),
    };
}

/// <summary>What the desk needs to know about a scanned entry-card QR before asking the scan service.</summary>
public static class EntryCardQr
{
    /// <summary>True for the length of either QR format; a typed card number is never that long in practice.</summary>
    public static bool LooksLikeToken(string? text) =>
        text is not null && (text.Length == ShortCardToken.DigitLength || text.Length == QrTokenFormat.DigitLength);

    /// <summary>True for a short gift-voucher QR (ADR-033), so an entry desk can send it to the games desk (ADR-034).</summary>
    public static bool IsGiftVoucherQr(string? text) => ShortCardToken.TryDecode(text, out _, QrPurpose.GiftVoucher);

    internal static bool TryNormalizeDigits(string? text, out string digits)
    {
        digits = string.Empty;
        if (text is null)
        {
            return false;
        }

        ReadOnlySpan<char> s = text.AsSpan().Trim();
        var ascii = new char[s.Length];
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            char d = c switch
            {
                >= '0' and <= '9' => c,
                >= '٠' and <= '٩' => (char)('0' + (c - '٠')),
                >= '۰' and <= '۹' => (char)('0' + (c - '۰')),
                _ => '\0',
            };
            if (d == '\0')
            {
                return false;
            }

            ascii[i] = d;
        }

        digits = new string(ascii);
        return true;
    }
}
