using System.IO.Abstractions;
using _42.Testing.UI.Automation.Runtime.TUnit;

namespace _42.Platform.UI.Admin.AutomationTests.Checks;

// Every <placeholder> of a JSON model gets its value from the test that reads the model, and no model writes out a key or an
// address that every run would share (PlaceholderNamesCheck). Plain
// TUnit tests, no target; the check of the suite is skipped when the test assembly runs outside the repository.
[Category(PlatformCategories.Checks)]
[Unreported]
public sealed class PlaceholderNamesTests
{
    private const string Sample = """
        public sealed class SampleTests
        {
            [Test]
            public async Task Sample_Test(SampleModel declared)
            {
                Placeholders.Set("key", PlatformData.Key());
                foreach (var number in new[] { 1, 2 })
                {
                    Placeholders.Set($"c{number}", PlatformData.Slug("c"));
                }

                var model = Fill(declared);
                Placeholders.Set("late", "too late");
                await Expect(page).ToContainTextAsync("<b>bold</b>");
            }
        }
        """;

    [Test]
    public async Task ThePlaceholdersOfTheModels_GetTheirValues()
    {
        if (PlaceholderNamesCheck.CheckRepository(new FileSystem()) is not { } problems)
        {
            Skip.Test("The test assembly runs outside the repository, so the sources are not at hand.");
            throw new InvalidOperationException("Unreachable.");
        }

        await Assert.That(problems).IsEmpty().Because(
            $"a placeholder without a value is typed into the page as it is, and a key that every run shares is there already in the second one:{Environment.NewLine}  {string.Join($"{Environment.NewLine}  ", problems)}");
    }

    // A name the test sets, a name of a loop, text that the test itself names, and text that is no placeholder.
    [Test]
    [Arguments("sbt.<key>")]
    [Arguments("exe.<key>.<c1>.<c2>")]
    [Arguments("at-<run>")]
    [Arguments("<b>bold</b>")]
    [Arguments("a < b > c, <1st>, <>")]
    public async Task AKnownName_IsNoProblem(string value)
    {
        await Assert.That(Problems(value)).IsEmpty();
    }

    // A misspelled name, one that only starts like the names of the loop, one that is set after Fill, and a name of the
    // target.
    [Test]
    [Arguments("sbt.<ky>", "ky")]
    [Arguments("<Key>", "Key")]
    [Arguments("exe.<key>.<c>", "c")]
    [Arguments("<late>", "late")]
    [Arguments("<project>", "project")]
    public async Task AnUnknownName_IsReported(string value, string name)
    {
        await Assert.That(Problems(value)).IsEquivalentTo(
            [$"SampleTests.json: Sample_Test(one): <{name}> gets no value; set it with Placeholders.Set(\"{name}\", …) before Fill, or correct its name."]);
    }

    // Without Fill no placeholder gets a value: not one that the test sets, and not the framework's own.
    [Test]
    [Arguments("sbt.<key>", "key")]
    [Arguments("at-<run>", "run")]
    public async Task ATestWithoutFill_ReportsEveryPlaceholder(string value, string name)
    {
        var source = Sample.Replace("Fill(declared)", "declared", StringComparison.Ordinal);
        await Assert.That(Problems(value, source)).IsEquivalentTo(
            [$"SampleTests.json: Sample_Test(one): <{name}> gets no value, because the test never calls Fill; take the model of Fill."]);
        await Assert.That(Problems("<b>bold</b>", source)).IsEmpty();
    }

    // What the second run on a deployed target finds again; the mock's data ends with the page, so a [MockOnly] test may
    // name one of its annotations.
    [Test]
    [Arguments("rst.billing")]
    [Arguments("exe.shop.billing.eu")]
    [Arguments("someone@example.com")]
    public async Task AKeyOrAnAddressWithoutAPlaceholder_IsReported(string value)
    {
        await Assert.That(Problems(value)).IsEquivalentTo(
            [$"SampleTests.json: Sample_Test(one): \"{value}\" is the same in every run, so the second run finds the data of the first; generate it and write a placeholder."]);
        await Assert.That(Problems(value, Sample.Replace("[Test]", "[Test]\n[MockOnly(\"the exhibition\")]", StringComparison.Ordinal))).IsEmpty();
    }

    // Texts that only look like one: a filter, a file name, a type code and a binding.
    [Test]
    [Arguments("key:rst.billing")]
    [Arguments("schema.rst.json")]
    [Arguments("rst")]
    [Arguments("@config(/base)")]
    public async Task AnotherText_IsNoProblem(string value)
    {
        await Assert.That(Problems(value)).IsEmpty();
    }

    private static IReadOnlyList<string> Problems(string value, string source = Sample)
    {
        var models = $$"""{ "Sample_Test": [ { "$name": "one", "nested": { "values": [ "{{value}}" ] } } ] }""";
        return PlaceholderNamesCheck.Problems(source, className => className == "SampleTests" ? models : null);
    }
}
