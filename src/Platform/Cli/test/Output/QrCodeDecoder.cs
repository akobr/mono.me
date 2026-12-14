using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using _42.Platform.Cli.Output;
using ZXing;
using ZXing.Common;
using ZXing.QrCode;

namespace _42.Platform.Cli.UnitTests.Output;

// Reads a QR code that sform drew back with a decoder of its own (ZXing.Net), so a test checks what a phone would read,
// not how the code was built: each half block is two modules, each module a block of gray pixels.
internal static partial class QrCodeDecoder
{
    private const int Scale = 4;

    // The text of the code of half-block lines (QrCodeText), or null when the decoder finds none.
    public static string? Decode(IReadOnlyList<string> lines)
    {
        var columns = lines.Max(line => line.Length);
        var width = columns * Scale;
        var height = lines.Count * 2 * Scale;
        var pixels = new byte[width * height];
        Array.Fill(pixels, (byte)255);

        for (var line = 0; line < lines.Count; line++)
        {
            for (var column = 0; column < lines[line].Length; column++)
            {
                var character = lines[line][column];
                Paint(pixels, width, column, line * 2, character is '█' or '▀');
                Paint(pixels, width, column, (line * 2) + 1, character is '█' or '▄');
            }
        }

        var source = new RGBLuminanceSource(pixels, width, height, RGBLuminanceSource.BitmapFormat.Gray8);
        var hints = new Dictionary<DecodeHintType, object> { [DecodeHintType.PURE_BARCODE] = true };
        return new QRCodeReader().decode(new BinaryBitmap(new HybridBinarizer(source)), hints)?.Text;
    }

    // The lines of the code in what QrCodeWriter wrote to the output: each line without the indent and the escape codes.
    public static IReadOnlyList<string> LinesOf(string output)
    {
        return output
            .Split('\n')
            .Select(line => EscapeCode().Replace(line.TrimEnd('\r'), string.Empty))
            .Where(line => line.Length > 0)
            .Select(line => line.StartsWith(QrCodeWriter.INDENT, StringComparison.Ordinal) ? line[QrCodeWriter.INDENT.Length..] : line)
            .ToList();
    }

    private static void Paint(byte[] pixels, int width, int column, int row, bool dark)
    {
        if (!dark)
        {
            return;
        }

        for (var y = row * Scale; y < (row + 1) * Scale; y++)
        {
            Array.Fill(pixels, (byte)0, (y * width) + (column * Scale), Scale);
        }
    }

    [GeneratedRegex("\u001b\\[[0-9;]*m")]
    private static partial Regex EscapeCode();
}
