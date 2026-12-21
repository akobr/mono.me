using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace _42.Crumble.SourceGenerator.UnitTests;

internal sealed class InMemoryText(string path, string text) : AdditionalText
{
    public override string Path => path;

    public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(text);
}
