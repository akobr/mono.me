using System.Globalization;

namespace _42.Platform.Exhibition.Apps.Crm;

// The number of a ticket in the format of the tenant, as BOOM-000000: the last run of zeros is the counter, and
// everything around it stays. A counter with more digits than zeros gets longer.
internal static class TicketNumbers
{
    private const string DefaultPrefix = "TICKET";
    private const int DefaultDigits = 6;

    public static string Format(string? numberFormat, string? prefix, int counter)
    {
        if (numberFormat is not null && FindCounter(numberFormat) is var (start, length) && length > 0)
        {
            return string.Concat(
                numberFormat.AsSpan(0, start),
                counter.ToString(new string('0', length), CultureInfo.InvariantCulture),
                numberFormat.AsSpan(start + length));
        }

        // A format without a zero says nothing about the counter: the prefix and six digits, as the data set does.
        var name = string.IsNullOrWhiteSpace(prefix) ? DefaultPrefix : prefix;
        return $"{name}-{counter.ToString(new string('0', DefaultDigits), CultureInfo.InvariantCulture)}";
    }

    private static (int Start, int Length) FindCounter(string numberFormat)
    {
        var end = numberFormat.LastIndexOf('0');

        if (end < 0)
        {
            return (0, 0);
        }

        var start = end;

        while (start > 0 && numberFormat[start - 1] == '0')
        {
            start--;
        }

        return (start, end - start + 1);
    }
}
