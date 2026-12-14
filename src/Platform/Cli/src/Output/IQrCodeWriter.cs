using System;

namespace _42.Platform.Cli.Output;

// Draws a QR code of an address in the terminal of the run, for a phone to scan.
public interface IQrCodeWriter
{
    // Writes the caption, then draws the QR code of address.AbsoluteUri on the standard output, and true. Else false:
    // nothing is written where the code is turned off or the output is no terminal to scan it from, and one lowlighted
    // line where the terminal is too small for it.
    bool TryWrite(Uri address, params object[] caption);
}
