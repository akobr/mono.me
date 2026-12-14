using System.Collections.Generic;
using System.Text;
using Net.Codecrete.QrCodeGenerator;

namespace _42.Platform.Cli.Output;

// A QR code as lines of text: two rows of modules per line, drawn with the half blocks ▀ ▄ █ and a space, so a module is
// one column wide and half a line high, about square in a terminal cell. The lines include the quiet zone of four light
// modules on every side that a scanner needs. A dark module is a drawn half; the caller paints the lines dark on light,
// so no line is trimmed. The size with the quiet zone is odd, so the last line has a light lower half.
internal static class QrCodeText
{
    public const int QUIET_ZONE = 4;

    private const char Both = '█';
    private const char Upper = '▀';
    private const char Lower = '▄';
    private const char Neither = ' ';

    // Error correction Medium at least: EncodeText picks the smallest version and raises the level while the version
    // stays, and mixes modes (the upper-case user code is an alphanumeric segment). The complete address of the hosted
    // AuthKit (63 characters) is version 4: 41 columns and 21 lines. Throws DataTooLongException when the payload fits
    // no version.
    public static IReadOnlyList<string> Render(string payload)
    {
        var code = QrCode.EncodeText(payload, QrCode.Ecc.Medium);
        var size = code.Size + (2 * QUIET_ZONE);
        var lines = new List<string>((size + 1) / 2);
        var line = new StringBuilder(size);

        for (var row = 0; row < size; row += 2)
        {
            line.Clear();

            for (var column = 0; column < size; column++)
            {
                // GetModule answers light outside the code, which draws the quiet zone.
                var upper = code.GetModule(column - QUIET_ZONE, row - QUIET_ZONE);
                var lower = code.GetModule(column - QUIET_ZONE, row + 1 - QUIET_ZONE);
                line.Append((upper, lower) switch
                {
                    (true, true) => Both,
                    (true, false) => Upper,
                    (false, true) => Lower,
                    _ => Neither,
                });
            }

            lines.Add(line.ToString());
        }

        return lines;
    }
}
