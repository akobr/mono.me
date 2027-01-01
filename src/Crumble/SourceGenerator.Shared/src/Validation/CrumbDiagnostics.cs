using Microsoft.CodeAnalysis;

namespace _42.Crumble.SourceGenerator.Validation;

/// <summary>
/// What the generator and its analyzer report on each host. A rule that only one host needs is in the generator of that
/// host, with an id of the same range: CRUMB0007 and CRUMB0009 are the ones of Orleans. The pre-compilation phase cannot
/// report diagnostics, so those about crumbs come from the validator in the standard phase, which has the semantic model.
/// </summary>
internal static class CrumbDiagnostics
{
    public static readonly DiagnosticDescriptor NotDiscovered = new(
        "CRUMB0001",
        "Crumb was not discovered",
        "The crumb '{0}' was not found when reading the source files as additional files, so no code was generated that runs it. Write the attribute as [Crumb] without an alias, in a source file of this project. A project with a project reference to the generator must import the targets file of the generator.",
        "Crumble",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor NotACrumbAttribute = new(
        "CRUMB0002",
        "Attribute named Crumb is not the Crumble attribute",
        "The method '{0}' has an attribute named Crumb, which is not _42.Crumble.CrumbAttribute, but code was generated that runs it as a crumb. Rename the attribute.",
        "Crumble",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor UnsupportedMethod = new(
        "CRUMB0003",
        "Unsupported crumb method",
        "The crumb '{0}' cannot be generated: {1}",
        "Crumble",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor UnsupportedClass = new(
        "CRUMB0004",
        "Unsupported crumb class",
        "The crumb '{0}' cannot be generated: its class {1}",
        "Crumble",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor DuplicateKey = new(
        "CRUMB0005",
        "Duplicate crumb key",
        "The crumbs {0} share the key '{1}'. Keys must be unique: set a different Key on the [Crumb] attribute. Overloads with the same number of parameters always need their own Key.",
        "Crumble",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor EventMismatch = new(
        "CRUMB0006",
        "Event does not match the crumb",
        "The crumb '{0}' has [{1}], so it must take a single parameter of type {2}",
        "Crumble",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor NonLiteralArgument = new(
        "CRUMB0008",
        "Attribute argument must be a literal",
        "The argument '{0}' of [{1}] on the crumb '{2}' must be a literal, because the generator reads it from syntax",
        "Crumble",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor TypeNeedsQualifying = new(
        "CRUMB0010",
        "Type must be qualified",
        "The crumb '{0}' uses the type '{1}', which is nested in a base class or written in another part of the class. Generated code cannot resolve it by that name: write it as '{2}'.",
        "Crumble",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor TypeMisread = new(
        "CRUMB0011",
        "Type must be written in full",
        "The crumb '{0}' uses the type '{1}', which the generator takes for another type, because it reads only the source file of the crumb: '{1}' is an alias from another file, or shares its name with a framework type. Write it as '{2}'.",
        "Crumble",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor DuplicateName = new(
        "CRUMB0012",
        "Duplicate name of generated code",
        "The generated code of the crumbs {0} would have the same name '{1}'. The name is made of the class and the method: rename one of them, or write overloads of a crumb in the same part of the class.",
        "Crumble",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    // Only FlowCallAnalyzer reports the following three. They cannot be configured: without them a call would fail only at
    // run time, and a project that lowers the severity of all analyzers would not know that it lowered these. From the
    // generator such an error would end the build before the compiler reports its own ones.
    public static readonly DiagnosticDescriptor NotACrumb = new(
        "CRUMB0013",
        "Call does not name a crumb",
        "The call cannot be replaced with a call of the crumb '{0}': {1}. Pass the name of a method with [Crumb], or call the crumb by its key from CrumbKeys.",
        "Crumble",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: WellKnownDiagnosticTags.NotConfigurable);

    public static readonly DiagnosticDescriptor CallMismatch = new(
        "CRUMB0014",
        "Call does not fit the crumb",
        "The crumb '{0}' {1}, but the call {2}",
        "Crumble",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: WellKnownDiagnosticTags.NotConfigurable);

    public static readonly DiagnosticDescriptor CallNotReplaced = new(
        "CRUMB0015",
        "Call of a crumb was not replaced",
        "The source generator did not replace '{0}' with a call of the crumb, so it would not run that crumb. It replaces only calls by name, and does not see what other generators write, such as a Razor file and the members it declares. Call the crumb by its key from CrumbKeys, or use only your own source files for the call.",
        "Crumble",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        customTags: WellKnownDiagnosticTags.NotConfigurable);
}
