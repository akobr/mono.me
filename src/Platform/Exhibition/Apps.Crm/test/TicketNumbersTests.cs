namespace _42.Platform.Exhibition.Apps.Crm.UnitTests;

// The number of a ticket in the format of the tenant: the last run of zeros is the counter.
public class TicketNumbersTests
{
    [Theory]
    [InlineData("BOOM-000000", 1, "BOOM-000001")]
    [InlineData("BOOM-000000", 42, "BOOM-000042")]
    [InlineData("KABOOM-000000", 7, "KABOOM-000007")]
    [InlineData("HIRE-000000", 123456, "HIRE-123456")]
    [InlineData("HIRE-000000", 1234567, "HIRE-1234567")]
    [InlineData("TKT-000", 5, "TKT-005")]
    [InlineData("0000", 12, "0012")]
    [InlineData("#000000/A", 3, "#000003/A")]
    [InlineData("B00M-000000", 9, "B00M-000009")]
    [InlineData("2026-0000-acme", 15, "2026-0015-acme")]
    public void TheZeros_AreTheCounter(string format, int counter, string expected)
    {
        TicketNumbers.Format(format, "IGNORED", counter).ShouldBe(expected);
    }

    // A format without a zero says nothing about a counter, as a binding that stayed as text says nothing at all.
    [Theory]
    [InlineData(null, "BOOM", "BOOM-000004")]
    [InlineData("BOOM-", "BOOM", "BOOM-000004")]
    [InlineData("", "HIRE", "HIRE-000004")]
    [InlineData(null, null, "TICKET-000004")]
    [InlineData("no counter here", " ", "TICKET-000004")]
    public void WithoutZeros_ItIsThePrefixAndSixDigits(string? format, string? prefix, string expected)
    {
        TicketNumbers.Format(format, prefix, 4).ShouldBe(expected);
    }
}
