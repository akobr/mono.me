using System.Text;
using _42.Crumble.SourceGenerator.Emit;
using _42.Crumble.SourceGenerator.Model;
using Microsoft.CodeAnalysis;

namespace _42.Crumble.SourceGenerator;

/// <summary>
/// What the source generator of one host adds to the source that all of them share: the code that runs a crumb there, and
/// the checks that only this host needs. It has no state, because the compiler calls the generator from many threads.
/// </summary>
/// <remarks>
/// The generated code gets the types of the user as they are written in their source file, whose using directives it
/// repeats, so the host writes every type of its own fully qualified.
/// </remarks>
internal abstract class CrumbHost
{
    /// <summary>
    /// The service that a generated executor needs to call a crumb. It is the first parameter of the constructor of the
    /// executor, before the optional <c>ICrumbExecutionContextProvider</c>.
    /// </summary>
    public abstract ExecutorService Service { get; }

    /// <summary>
    /// What to report when the compiler has no pre-compilation phase, or <see langword="null"/> when no other generator has
    /// to see what this one writes.
    /// </summary>
    public abstract DiagnosticDescriptor? MissingPreCompilationPhase { get; }

    /// <summary>
    /// Writes the statements of an executor's method: they call the crumb with <c>input</c>, when it has one, under the
    /// context that the caller runs in, and return the task of the crumb.
    /// </summary>
    public abstract void WriteExecutorMethod(StringBuilder source, CrumbModel crumb);

    /// <summary>
    /// Writes the types that run one crumb, in the namespace of its class. <see cref="CrumbRunEmitter"/> writes the run
    /// itself, and <see cref="CrumbModel.GeneratedName"/> is the base of their names.
    /// </summary>
    public abstract void WriteCrumb(StringBuilder source, CrumbClassModel @class, CrumbModel crumb);

    /// <summary>Gives the files that this host needs once for each assembly.</summary>
    /// <param name="classes">All classes with crumbs, always in the same order.</param>
    /// <param name="namespace">The namespace of <c>AddCrumbs()</c>.</param>
    /// <param name="suffix">Makes the name of a class unique among the assemblies of an application.</param>
    public virtual IEnumerable<(string HintName, string Source)> EmitAssemblyFiles(IReadOnlyCollection<CrumbClassModel> classes, string @namespace, string suffix) => [];

    /// <summary>Writes what <c>AddCrumbs()</c> does more on this host, with the services in <c>@this</c>.</summary>
    public virtual void WriteRegistrations(StringBuilder source)
    {
        // no operation
    }

    /// <summary>Finds what this host cannot do for a crumb that is right otherwise, such as a type it cannot send.</summary>
    /// <param name="crumb">The method of the crumb.</param>
    /// <param name="name">Its name for a message.</param>
    public virtual IEnumerable<(DiagnosticDescriptor Rule, string[] Arguments)> Check(IMethodSymbol crumb, string name) => [];
}
