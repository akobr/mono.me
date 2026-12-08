using System.Globalization;

namespace _42.Platform.Storyteller.ChangeEvents;

// The number of an event in its view's log. The CloudEvents attribute sequence is a string that orders
// lexicographically within its source, so the number is written with 20 zero-padded digits.
public static class ChangeEventSequence
{
    public const int Digits = 20;

    public static string Format(long sequence)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(sequence);
        return sequence.ToString("D20", CultureInfo.InvariantCulture);
    }

    // Only the digits of Format: no sign, no white space, at most 20 digits.
    public static bool TryParse(string? text, out long sequence)
    {
        sequence = 0;

        if (string.IsNullOrEmpty(text) || text.Length > Digits || !text.All(char.IsAsciiDigit))
        {
            return false;
        }

        return long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out sequence);
    }
}
