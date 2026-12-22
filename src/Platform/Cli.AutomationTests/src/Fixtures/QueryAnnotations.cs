using _42.Platform.Cli.AutomationTests.Data;

namespace _42.Platform.Cli.AutomationTests.Fixtures;

// The annotations that the query cases of story read (ANN-LST-02 to -06), named without any I/O, so a self test checks
// them (QueryAnnotationsSelfTests). Eleven generated parts make 16 keys:
//   sbt.<s>, rst.<r>, usg.<s>.<r>                                  252, 253, 255
//   cnt.<s>.<c>, cnt.<s>.<c2>, exe.<s>.<r>.<c>, exe.<s>.<r>.<c2>     253, 255
//   sbt.<s2>, rst.<r2>, usg.<s2>.<r2>                              251 and 252, as what a query must leave out
//   rst.<n>, sbt.<n>                                               251: one responsibility and one subject of a name
//   rst.<p>, unt.<p>.<u>, unt.<p>.<u2>                             254: <p> has no usage, so its descendants are its units
//   unt.<r2>.<u3>                                                  254, as what the query must leave out
public sealed record QueryAnnotations
{
    private QueryAnnotations(CliData data)
    {
        SubjectName = data.AnnotationPart();
        ResponsibilityName = data.AnnotationPart();
        ContextName = data.AnnotationPart();
        OtherContextName = data.AnnotationPart();
        OtherSubjectName = data.AnnotationPart();
        OtherResponsibilityName = data.AnnotationPart();
        CommonName = data.AnnotationPart();
        ParentName = data.AnnotationPart();
        UnitNames = [data.AnnotationPart(), data.AnnotationPart()];
        OtherUnitName = data.AnnotationPart();
    }

    public string SubjectName { get; }

    public string ResponsibilityName { get; }

    public string ContextName { get; }

    public string OtherContextName { get; }

    public string OtherSubjectName { get; }

    public string OtherResponsibilityName { get; }

    // The name of NamedResponsibility and NamedSubject.
    public string CommonName { get; }

    public string ParentName { get; }

    public IReadOnlyList<string> UnitNames { get; }

    public string OtherUnitName { get; }

    public string Subject => Key(CliData.Subject, SubjectName);

    public string Responsibility => Key(CliData.Responsibility, ResponsibilityName);

    public string Usage => Key(CliData.Usage, SubjectName, ResponsibilityName);

    public string Context => Key(CliData.Context, SubjectName, ContextName);

    public string OtherContext => Key(CliData.Context, SubjectName, OtherContextName);

    public string Execution => Key(CliData.Execution, SubjectName, ResponsibilityName, ContextName);

    public string OtherExecution => Key(CliData.Execution, SubjectName, ResponsibilityName, OtherContextName);

    public string OtherSubject => Key(CliData.Subject, OtherSubjectName);

    public string OtherResponsibility => Key(CliData.Responsibility, OtherResponsibilityName);

    public string OtherUsage => Key(CliData.Usage, OtherSubjectName, OtherResponsibilityName);

    public string NamedResponsibility => Key(CliData.Responsibility, CommonName);

    public string NamedSubject => Key(CliData.Subject, CommonName);

    public string Parent => Key(CliData.Responsibility, ParentName);

    // The two units of Parent.
    public IReadOnlyList<string> Units => [.. UnitNames.Select(name => Key(CliData.Unit, ParentName, name))];

    public string OtherUnit => Key(CliData.Unit, OtherResponsibilityName, OtherUnitName);

    // Every key, ancestors first: the order in which the fixture creates them.
    public IReadOnlyList<string> Keys =>
    [
        Subject,
        Responsibility,
        Usage,
        Context,
        OtherContext,
        Execution,
        OtherExecution,
        OtherSubject,
        OtherResponsibility,
        OtherUsage,
        NamedResponsibility,
        NamedSubject,
        Parent,
        .. Units,
        OtherUnit,
    ];

    // The generated names by placeholder, for the output models of the tests that read the view: each key by its member
    // in lower case with hyphens (the units numbered), each generated part of a key with -name, because the tree prints
    // it alone, and common-name only for the part that two keys share.
    public IReadOnlyDictionary<string, string> Placeholders => new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["subject"] = Subject,
        ["subject-name"] = SubjectName,
        ["responsibility"] = Responsibility,
        ["responsibility-name"] = ResponsibilityName,
        ["usage"] = Usage,
        ["context"] = Context,
        ["context-name"] = ContextName,
        ["other-context"] = OtherContext,
        ["other-context-name"] = OtherContextName,
        ["execution"] = Execution,
        ["other-execution"] = OtherExecution,
        ["other-subject"] = OtherSubject,
        ["other-subject-name"] = OtherSubjectName,
        ["other-responsibility"] = OtherResponsibility,
        ["other-responsibility-name"] = OtherResponsibilityName,
        ["other-usage"] = OtherUsage,
        ["named-responsibility"] = NamedResponsibility,
        ["named-subject"] = NamedSubject,
        ["common-name"] = CommonName,
        ["parent"] = Parent,
        ["parent-name"] = ParentName,
        ["unit-1"] = Units[0],
        ["unit-1-name"] = UnitNames[0],
        ["unit-2"] = Units[1],
        ["unit-2-name"] = UnitNames[1],
        ["other-unit"] = OtherUnit,
        ["other-unit-name"] = OtherUnitName,
    };

    // The names from the data (CliData over the fixture's SeededData): the same seed gives the same names.
    public static QueryAnnotations Create(CliData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return new QueryAnnotations(data);
    }

    private static string Key(string code, params string[] parts)
    {
        return $"{code}.{string.Join('.', parts)}";
    }
}
