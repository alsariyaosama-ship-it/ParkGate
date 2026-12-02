using ParkGate.Domain.EntryCards;
using Shouldly;

namespace ParkGate.Domain.Tests.EntryCards;

public sealed class ShortCardTokenTests
{
    [Fact]
    public void Encode_AnyCardId_Gives40AsciiDigitsStartingWithTheVersion()
    {
        var text = ShortCardToken.Encode(Guid.NewGuid());

        text.Length.ShouldBe(40);
        text.Length.ShouldBe(ShortCardToken.DigitLength);
        text.All(char.IsAsciiDigit).ShouldBeTrue();
        text[0].ShouldBe('2');
    }

    [Theory]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    [InlineData("ffffffff-ffff-ffff-ffff-ffffffffffff")]
    [InlineData("3f2504e0-4f89-11d3-9a0c-0305e82c3301")]
    public void TryDecode_EncodedCardId_RoundTrips(string id)
    {
        var cardId = Guid.Parse(id);

        ShortCardToken.TryDecode(ShortCardToken.Encode(cardId), out var decoded).ShouldBeTrue();

        decoded.ShouldBe(cardId);
    }

    [Fact]
    public void TryDecode_ArabicIndicDigitsAndSurroundingSpaces_AreAccepted()
    {
        var cardId = Guid.NewGuid();
        var arabic = new string(ShortCardToken.Encode(cardId).Select(c => (char)('٠' + (c - '0'))).ToArray());

        ShortCardToken.TryDecode($"  {arabic}\r\n", out var decoded).ShouldBeTrue();

        decoded.ShouldBe(cardId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("12345")]
    [InlineData("1000000000000000000000000000000000000000")] // wrong version
    [InlineData("2999999999999999999999999999999999999999")] // above 128 bits
    [InlineData("20000000000000000000000000000000000000a0")] // not a digit
    [InlineData("20000000000000000000000000000000000000000")] // 41 digits
    public void TryDecode_NotAShortToken_ReturnsFalse(string? text)
    {
        ShortCardToken.TryDecode(text, out _).ShouldBeFalse();
    }

    [Fact]
    public void LooksLikeToken_BothFormatsYesCardNumberNo()
    {
        EntryCardQr.LooksLikeToken(new string('1', ShortCardToken.DigitLength)).ShouldBeTrue();
        EntryCardQr.LooksLikeToken(new string('1', QrTokenFormat.DigitLength)).ShouldBeTrue();
        EntryCardQr.LooksLikeToken("123456").ShouldBeFalse();
    }
}

public sealed class ShortGiftTokenTests
{
    [Fact]
    public void Encode_GiftVoucher_StartsWith3AndRoundTripsOnlyAsAGift()
    {
        var id = Guid.NewGuid();

        var text = ShortCardToken.Encode(id, QrPurpose.GiftVoucher);

        text.Length.ShouldBe(ShortCardToken.DigitLength);
        text[0].ShouldBe('3');
        ShortCardToken.TryDecode(text, out var decoded, QrPurpose.GiftVoucher).ShouldBeTrue();
        decoded.ShouldBe(id);
        ShortCardToken.TryDecode(text, out _).ShouldBeFalse();
    }

    [Fact]
    public void TryDecode_EntryCardAsGift_ReturnsFalse()
    {
        var card = ShortCardToken.Encode(Guid.NewGuid());

        ShortCardToken.TryDecode(card, out _, QrPurpose.GiftVoucher).ShouldBeFalse();
    }

    // ── ADR-034: an entry desk recognises a gift QR to send it to the games desk ──

    [Fact]
    public void IsGiftVoucherQr_TrueOnlyForTheShortGiftQr()
    {
        var id = Guid.NewGuid();
        var gift = ShortCardToken.Encode(id, QrPurpose.GiftVoucher);
        var arabicGift = string.Concat(gift.Select(c => (char)('٠' + (c - '0'))));

        EntryCardQr.IsGiftVoucherQr(gift).ShouldBeTrue();
        EntryCardQr.IsGiftVoucherQr(arabicGift).ShouldBeTrue();
        EntryCardQr.IsGiftVoucherQr(ShortCardToken.Encode(id)).ShouldBeFalse();
        EntryCardQr.IsGiftVoucherQr("3123456").ShouldBeFalse();
        EntryCardQr.IsGiftVoucherQr(null).ShouldBeFalse();
    }
}
