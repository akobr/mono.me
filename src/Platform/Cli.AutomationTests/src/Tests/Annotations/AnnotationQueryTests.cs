using _42.Platform.Cli.AutomationTests.Fixtures;
using _42.Platform.Cli.AutomationTests.Running;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;

namespace _42.Platform.Cli.AutomationTests.Tests.Annotations;

// List and Query: the queries of sform story (-r and -s by name, -u, -c, -e, -d, -t and -b), which only read. The 16
// annotations they query are in one view of Target:Project that an Editor creates once per run (AnnotationQueriesFixture,
// the property Queries; the names in QueryAnnotations): the default view holds every annotation the runs ever created, so
// a query there would match the names of other runs. Every test of the class reads the view, and a set-up that failed
// fails them all with its message; cases 235, 256 and 257 of the sub-folder are in AnnotationListTests.
[Area(Area.Annotations)]
public sealed class AnnotationQueryTests : CliTest
{
    [ClassDataSource<AnnotationQueriesFixture>(Shared = SharedType.Keyed, Key = AnnotationQueriesFixture.SharedKey)]
    public required AnnotationQueriesFixture Queries { get; init; }

    // ANN-LST-02: -r and -s query responsibilities and subjects by name.
    // The shared view holds rst.<n> and sbt.<n> (the common name part) and responsibilities and subjects of other names;
    // as a Reader, story -r <n> and --responsibilities <n> list only rst.<n> under "# Responsibilities", story -s <n> and
    // --subjects <n> only sbt.<n> under "# Subjects".
    [Test]
    [TestCase(251)]
    [UserRole(Role.Reader)]
    [Covers("story", "-r", "--responsibilities", "-s", "--subjects")]
    public async Task Story_QueryByName_Filters()
    {
        var annotations = ReadQueries();

        var number = 1;
        foreach (var option in new[] { "-r", "--responsibilities" })
        {
            await Step(number++, $"Run sform story {option} with the name");
            var query = (await Sform(InProject("story", option, annotations.CommonName))).ShouldSucceed();
            await Assert.That(AnnotationOutput.Section(query, "Responsibilities")).IsEquivalentTo(new[] { annotations.NamedResponsibility });
            await Assert.That(AnnotationOutput.Keys(query)).IsEquivalentTo(new[] { annotations.NamedResponsibility });
        }

        foreach (var option in new[] { "-s", "--subjects" })
        {
            await Step(number++, $"Run sform story {option} with the name");
            var query = (await Sform(InProject("story", option, annotations.CommonName))).ShouldSucceed();
            await Assert.That(AnnotationOutput.Section(query, "Subjects")).IsEquivalentTo(new[] { annotations.NamedSubject });
            await Assert.That(AnnotationOutput.Keys(query)).IsEquivalentTo(new[] { annotations.NamedSubject });
        }
    }

    // ANN-LST-03: -u adds the usages of the queried responsibilities or subjects.
    // The shared view holds the usage usg.<s>.<r> below sbt.<s> and rst.<r>, and another usage of other names; as a
    // Reader, story -s <s> -u lists sbt.<s> under "# Subjects" and only usg.<s>.<r> under "# Usages", and story -r <r>
    // --usages lists rst.<r> under "# Responsibilities" and the same usage under "# Usages".
    [Test]
    [TestCase(252)]
    [UserRole(Role.Reader)]
    [Covers("story", "-u", "--usages")]
    public async Task Story_Usages_Combined()
    {
        var annotations = ReadQueries();

        await Step(1, "Run sform story -s with the subject's name -u");
        var bySubject = (await Sform(InProject("story", "-s", annotations.SubjectName, "-u"))).ShouldSucceed();
        await Assert.That(AnnotationOutput.Section(bySubject, "Subjects")).IsEquivalentTo(new[] { annotations.Subject });
        await Assert.That(AnnotationOutput.Section(bySubject, "Usages")).IsEquivalentTo(new[] { annotations.Usage });

        await Step(2, "Run sform story -r with the responsibility's name --usages");
        var byResponsibility = (await Sform(InProject("story", "-r", annotations.ResponsibilityName, "--usages"))).ShouldSucceed();
        await Assert.That(AnnotationOutput.Section(byResponsibility, "Responsibilities")).IsEquivalentTo(new[] { annotations.Responsibility });
        await Assert.That(AnnotationOutput.Section(byResponsibility, "Usages")).IsEquivalentTo(new[] { annotations.Usage });
    }

    // ANN-LST-04: -c queries contexts, and -e adds executions.
    // The shared view holds the contexts cnt.<s>.<c> and cnt.<s>.<c2> and their executions exe.<s>.<r>.<c> and
    // exe.<s>.<r>.<c2> (with the subject, the responsibility and the usage above them); as a Reader, story -c <c> lists
    // only cnt.<s>.<c>; story --contexts <c> -e lists it under "# Contexts" and then its execution only under
    // "# Executions"; story -r <r> --executions lists rst.<r> and both executions.
    [Test]
    [TestCase(253)]
    [UserRole(Role.Reader)]
    [Covers("story", "-c", "--contexts", "-e", "--executions")]
    public async Task Story_ContextsAndExecutions()
    {
        var annotations = ReadQueries();

        await Step(1, "Run sform story -c with the context's name");
        var contexts = (await Sform(InProject("story", "-c", annotations.ContextName))).ShouldSucceed();
        await Assert.That(AnnotationOutput.Section(contexts, "Contexts")).IsEquivalentTo(new[] { annotations.Context });
        await Assert.That(AnnotationOutput.Keys(contexts)).IsEquivalentTo(new[] { annotations.Context });

        await Step(2, "Run sform story --contexts with the context's name -e");
        var withExecutions = (await Sform(InProject("story", "--contexts", annotations.ContextName, "-e"))).ShouldSucceed();
        await Assert.That(AnnotationOutput.Section(withExecutions, "Contexts")).IsEquivalentTo(new[] { annotations.Context });
        await Assert.That(AnnotationOutput.Section(withExecutions, "Executions")).IsEquivalentTo(new[] { annotations.Execution });
        await Assert.That(AnnotationOutput.IndexOfLine(withExecutions.Lines, "# Contexts"))
            .IsLessThan(AnnotationOutput.IndexOfLine(withExecutions.Lines, "# Executions"));

        await Step(3, "Run sform story -r with the responsibility's name --executions");
        var byResponsibility = (await Sform(InProject("story", "-r", annotations.ResponsibilityName, "--executions"))).ShouldSucceed();
        await Assert.That(AnnotationOutput.Section(byResponsibility, "Responsibilities")).IsEquivalentTo(new[] { annotations.Responsibility });
        await Assert.That(AnnotationOutput.Section(byResponsibility, "Executions")).IsEquivalentTo(new[] { annotations.Execution, annotations.OtherExecution });
    }

    // ANN-LST-05: -d lists the descendants of one annotation.
    // The shared view holds <rst> (rst.<p>, without a usage) with two units and another responsibility with a unit; as a
    // Reader, story -d <rst> and story --descendants <rst> list the two units of <rst> under "# All descendants", and
    // nothing else.
    [Test]
    [TestCase(254)]
    [UserRole(Role.Reader)]
    [Covers("story", "-d", "--descendants")]
    public async Task Story_Descendants_Listed()
    {
        var annotations = ReadQueries();

        var number = 1;
        foreach (var option in new[] { "-d", "--descendants" })
        {
            await Step(number++, $"Run sform story {option} with the responsibility");
            var descendants = (await Sform(InProject("story", option, annotations.Parent))).ShouldSucceed();
            await Assert.That(AnnotationOutput.Section(descendants, "All descendants")).IsEquivalentTo(annotations.Units);
            await Assert.That(AnnotationOutput.Keys(descendants)).IsEquivalentTo(annotations.Units);
        }
    }

    // ANN-LST-06: -t renders a tree by subjects, and -b picks the tree's root type.
    // The shared view holds sbt.<s>, rst.<r>, their usage, the contexts <c1> and <c2> of <s> and the executions of <r>
    // in both, among the other annotations of the queries. As a Reader, story -t, story --tree -b sbt and story -t
    // --tree-root subject print "Tree of subjects" with <s> [subject], below it the contexts and below each context <r>
    // [responsibility]; story -t --tree-root rst, story -t -b responsibility and story -b rst (-b implies -t) print "Tree
    // of responsibilities" with <r> [responsibility], below it <s> [subject] and below that both contexts (two, so the
    // tree keeps them: a subject with a single context is shown without it). story -t -b context ends with exit 2, the
    // accepted values on stderr, and no tree.
    [Test]
    [TestCase(255)]
    [UserRole(Role.Reader)]
    [Covers("story", "-t", "--tree", "-b", "--tree-root", "--tree-root=sbt", "--tree-root=subject", "--tree-root=rst", "--tree-root=responsibility")]
    public async Task Story_Tree_Rendered()
    {
        var annotations = ReadQueries();
        var subjectNode = $"{annotations.SubjectName} [subject]";
        var responsibilityNode = $"{annotations.ResponsibilityName} [responsibility]";
        var contextNode = $"{annotations.ContextName} [context]";
        var otherContextNode = $"{annotations.OtherContextName} [context]";

        var number = 1;
        foreach (var arguments in new[] { new[] { "story", "-t" }, new[] { "story", "--tree", "-b", "sbt" }, new[] { "story", "-t", "--tree-root", "subject" } })
        {
            await Step(number++, $"Run sform {string.Join(' ', arguments)}");
            var subjects = (await Sform(InProject(arguments))).ShouldSucceed().ShouldContain("Tree of subjects").ShouldNotContain("Tree of responsibilities");
            var lines = subjects.Lines;
            var subjectLine = AnnotationOutput.IndexOfLine(lines, subjectNode);
            var contextLine = AnnotationOutput.IndexOfLine(lines, contextNode);
            await Assert.That(subjectLine).IsGreaterThanOrEqualTo(0);
            await Assert.That(contextLine).IsGreaterThan(subjectLine);
            await Assert.That(AnnotationOutput.IndexOfLine(lines, responsibilityNode, contextLine + 1)).IsGreaterThan(contextLine);
            await Assert.That(AnnotationOutput.IndexOfLine(lines, otherContextNode)).IsGreaterThan(subjectLine);
        }

        foreach (var arguments in new[] { new[] { "story", "-t", "--tree-root", "rst" }, new[] { "story", "-t", "-b", "responsibility" }, new[] { "story", "-b", "rst" } })
        {
            await Step(number++, $"Run sform {string.Join(' ', arguments)}");
            var responsibilities = (await Sform(InProject(arguments))).ShouldSucceed().ShouldContain("Tree of responsibilities").ShouldNotContain("Tree of subjects");
            var lines = responsibilities.Lines;
            var responsibilityLine = AnnotationOutput.IndexOfLine(lines, responsibilityNode);
            var subjectLine = AnnotationOutput.IndexOfLine(lines, subjectNode);
            await Assert.That(responsibilityLine).IsGreaterThanOrEqualTo(0);
            await Assert.That(subjectLine).IsGreaterThan(responsibilityLine);
            await Assert.That(AnnotationOutput.IndexOfLine(lines, contextNode)).IsGreaterThan(subjectLine);
            await Assert.That(AnnotationOutput.IndexOfLine(lines, otherContextNode)).IsGreaterThan(subjectLine);
        }

        await Step(7, "Run sform story -t -b context");
        (await Sform(InProject("story", "-t", "-b", "context")))
            .ShouldExitWith(CliExit.WrongInput)
            .ShouldContain("Unknown tree root 'context'; use subject (sbt) or responsibility (rst).", SformStream.StdErr)
            .ShouldNotContain("Tree of");
    }

    // Acts in the shared view, and names its annotations for the output model.
    private QueryAnnotations ReadQueries()
    {
        RequireTargetProject("reads the shared view of the annotation queries");
        UseProject(Target.ProjectKey, Queries.View);
        Placeholders.Set("queries-view", Queries.View);
        foreach (var (name, value) in Queries.Annotations.Placeholders)
        {
            Placeholders.Set(name, value);
        }

        return Queries.Annotations;
    }
}
