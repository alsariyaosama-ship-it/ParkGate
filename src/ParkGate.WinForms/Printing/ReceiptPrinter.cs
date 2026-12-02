using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Printing;
using ParkGate.WinForms.Common;

namespace ParkGate.WinForms.Printing;

/// <summary>
/// Prints a <see cref="ReceiptSlip"/> on 80 mm cashier paper (R7.12). Units are hundredths of an inch, the
/// printer's page unit. The page is as long as its content plus blank paper for the automatic cutter.
/// </summary>
public static class ReceiptPrinter
{
    public const int PaperWidth = 315;      // 80 mm
    public const int SideMargin = 16;       // 4 mm
    public const int TopMargin = 16;        // 4 mm
    public const int PrintableWidth = PaperWidth - (2 * SideMargin);
    public const int PageWidth = PrintableWidth;  // 72 mm, the print head width of an 80 mm thermal printer
    public const int QrSize = 200;          // about 51 mm, large enough for a desk scanner
    public const int ItemGap = 8;           // 2 mm
    public const int CutterFeed = 80;       // 20 mm of blank paper so the cut does not touch the text
    public const int BannerPadding = 8;     // 2 mm of black above and below the banner text

    private const string PaperName = "Receipt 80 mm";

    public sealed record PlacedItem(SlipItem Item, int Top, int Height);

    public sealed record SlipLayout(IReadOnlyList<PlacedItem> Items, int PageHeight);

    /// <summary>Stacks the items top to bottom; <paramref name="measureText"/> returns a text's height.</summary>
    public static SlipLayout Layout(ReceiptSlip slip, Func<SlipText, int> measureText)
    {
        var placed = new List<PlacedItem>();
        var top = TopMargin;
        foreach (var item in slip.Items)
        {
            var height = item switch
            {
                SlipText { Style: SlipTextStyle.Banner } banner => measureText(banner) + (2 * BannerPadding),
                SlipText text => measureText(text),
                _ => QrSize,
            };
            placed.Add(new PlacedItem(item, top, height));
            top += height + ItemGap;
        }

        var last = placed[^1];
        return new SlipLayout(placed, last.Top + last.Height + CutterFeed);
    }

    /// <summary>
    /// A document sized to the slip; the caller shows the print dialog (or prints silently) and disposes it.
    /// <paramref name="qr"/> may be null only for a slip without a <see cref="SlipQr"/> (the entry receipt).
    /// </summary>
    public static PrintDocument CreateDocument(ReceiptSlip slip, Image? qr)
    {
        if (qr is null && slip.Items.Any(i => i is SlipQr))
        {
            throw new ArgumentException("The slip has a QR code but no image was given.", nameof(qr));
        }

        var layout = Layout(slip, MeasureOnScreen);
        var document = new PrintDocument { DocumentName = PaperName, OriginAtMargins = false };
        // The page is the 72 mm the print head covers, not the 80 mm paper: asked for 315, the XP-80C driver
        // reports all 315 as printable, but the head prints only 283 and the right 8 mm were cut (2026-12-02).
        // Its own 80 mm paper is "80(72.1)", 283 wide, and the head is centered on the roll.
        document.DefaultPageSettings.PaperSize = new PaperSize(PaperName, PageWidth, layout.PageHeight);
        document.DefaultPageSettings.Margins = new Margins(0, 0, 0, 0);
        // A PrintDialog (QR card, gift voucher) can put the printer's default paper back; every page uses ours.
        var pageSize = document.DefaultPageSettings.PaperSize;
        document.QueryPageSettings += (_, e) =>
        {
            e.PageSettings.PaperSize = pageSize;
            e.PageSettings.Margins = new Margins(0, 0, 0, 0);
        };
        document.PrintPage += (_, e) =>
        {
            if (e.Graphics != null)
            {
                Draw(e.Graphics, layout, qr, PlaceContent(e.PageSettings.PrintableArea.Width));
            }
        };
        return document;
    }

    /// <summary>Where the content column goes inside the printer's printable area, and how much it shrinks.</summary>
    public sealed record ContentPlacement(float OffsetX, float Scale);

    /// <summary>
    /// With <c>OriginAtMargins = false</c> the drawing origin is the left edge of the printer's printable area.
    /// A printable area wider than the 72 mm page is not trusted: the XP-80C reports 80 mm for an 80 mm page while
    /// its head prints 72 mm, so centering in that width would push the slip 4 mm right (2026-12-02). A narrower area
    /// (a 58 mm printer) is real: the column is centered in it and shrunk evenly, so the measured line heights hold.
    /// </summary>
    public static ContentPlacement PlaceContent(float printableAreaWidth)
    {
        var available = printableAreaWidth > 0 ? Math.Min(printableAreaWidth, PageWidth) : PageWidth;
        var scale = Math.Min(1f, available / PrintableWidth);
        return new ContentPlacement((available - (PrintableWidth * scale)) / 2f, scale);
    }

    /// <summary>
    /// Two tiny dots at the left and right edges of the page. The XP-80C driver trims blank columns from both sides
    /// and prints what is left from a fixed position, so a slip without ink near its edges came out about 5 mm right
    /// of center (2026-12-02). With ink at both edges nothing is trimmed and the page prints where it is.
    /// </summary>
    public static RectangleF[] EdgeMarks(float pageWidth) =>
    [
        new RectangleF(0, 0, EdgeMarkSize, EdgeMarkSize),
        new RectangleF(pageWidth - EdgeMarkSize, 0, EdgeMarkSize, EdgeMarkSize),
    ];

    private const float EdgeMarkSize = 1f;  // 0.25 mm, about two printer dots at 203 dpi

    private static void Draw(Graphics g, SlipLayout layout, Image? qr, ContentPlacement placement)
    {
        g.InterpolationMode = InterpolationMode.NearestNeighbor; // crisp QR modules
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.FillRectangles(Brushes.Black, EdgeMarks(PageWidth));
        g.TranslateTransform(placement.OffsetX, 0);
        g.ScaleTransform(placement.Scale, placement.Scale);
        using var format = CenteredRtl();
        foreach (var placed in layout.Items)
        {
            if (placed.Item is SlipText { Style: SlipTextStyle.Banner } banner)
            {
                using var font = FontFor(banner.Style);
                g.FillRectangle(Brushes.Black, 0, placed.Top, PrintableWidth, placed.Height);
                var area = new RectangleF(0, placed.Top + BannerPadding, PrintableWidth, placed.Height - (2 * BannerPadding));
                g.DrawString(banner.Text, font, Brushes.White, area, format);
            }
            else if (placed.Item is SlipText text)
            {
                using var font = FontFor(text.Style);
                var area = new RectangleF(0, placed.Top, PrintableWidth, placed.Height);
                g.DrawString(text.Text, font, Brushes.Black, area, format);
            }
            else if (qr is not null)
            {
                g.DrawImage(qr, (PrintableWidth - QrSize) / 2, placed.Top, QrSize, QrSize);
            }
        }
    }

    private static int MeasureOnScreen(SlipText text)
    {
        using var bitmap = new Bitmap(1, 1);
        using var g = Graphics.FromImage(bitmap);
        g.PageUnit = GraphicsUnit.Inch;
        using var font = FontFor(text.Style);
        using var format = CenteredRtl();
        var size = g.MeasureString(text.Text, font, new SizeF(PrintableWidth / 100f, 100f), format);
        return (int)Math.Ceiling(size.Height * 100);
    }

    private static StringFormat CenteredRtl() => new(StringFormatFlags.DirectionRightToLeft)
    {
        Alignment = StringAlignment.Center,
        LineAlignment = StringAlignment.Near,
        Trimming = StringTrimming.Word,
    };

    private static Font FontFor(SlipTextStyle style) => style switch
    {
        SlipTextStyle.Title or SlipTextStyle.Banner => AppFont.CreateFont(16F, FontStyle.Bold),
        SlipTextStyle.Company => AppFont.CreateFont(10F, FontStyle.Bold),
        SlipTextStyle.Park => AppFont.CreateFont(12F, FontStyle.Bold),
        SlipTextStyle.Emphasis => AppFont.CreateFont(10F, FontStyle.Bold),
        SlipTextStyle.TotalLabel => AppFont.CreateFont(14F, FontStyle.Bold),
        SlipTextStyle.Total => AppFont.CreateFont(26F, FontStyle.Bold),
        SlipTextStyle.Small => AppFont.CreateFont(9F, FontStyle.Regular),
        _ => AppFont.CreateFont(10F, FontStyle.Regular),
    };
}
