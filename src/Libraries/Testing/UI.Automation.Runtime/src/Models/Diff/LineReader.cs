namespace _42.Testing.UI.Automation.Runtime.Models.Diff;

// Reads the lines of one recording for the comparison with another one. In a line's key every placeholder of the test is
// its value again and is then normalised, so another name of a placeholder is no change. That needs the placeholders of
// both recordings (named); a placeholder that both know stays a name when its values are different things, such as the
// user.
internal sealed class LineReader
{
    private readonly ComparisonText text;
    private readonly TextMap placeholders;

    public LineReader(InputModelFile? own, ComparisonText text, InputModelFile? other, ComparisonText otherText, bool named)
    {
        this.text = text;
        placeholders = new TextMap(named ? ValuesOf(own!, text, other!, otherText) : []);
    }

    public ComparedLine Read(string line)
    {
        var names = new List<string>();
        return new ComparedLine(line, text.Normalize(placeholders.Replace(line), names), names);
    }

    private static IEnumerable<KeyValuePair<string, string>> ValuesOf(InputModelFile own, ComparisonText text, InputModelFile other, ComparisonText otherText)
    {
        var target = ComparisonText.TargetNamesOf(own);
        return own.Placeholders.Where(pair => pair.Value is not null
            && !target.Contains(pair.Key)
            && (other.Placeholders.GetValueOrDefault(pair.Key) is not { } theirs
                || string.Equals(text.Normalize(pair.Value), otherText.Normalize(theirs), StringComparison.Ordinal)));
    }
}
