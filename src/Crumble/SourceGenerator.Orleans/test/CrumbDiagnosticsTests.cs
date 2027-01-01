using System.Reflection;
using _42.Crumble.SourceGenerator.Validation;
using Microsoft.CodeAnalysis;
using Shouldly;
using Xunit;

namespace _42.Crumble.SourceGenerator.UnitTests;

public class CrumbDiagnosticsTests
{
    /// <summary>The generator of each host has these rules, so their texts must be right on all of them.</summary>
    [Fact]
    public void The_rules_of_all_hosts_say_nothing_about_one_host()
    {
        var rules = Rules(typeof(CrumbDiagnostics));

        rules.ShouldNotBeEmpty();

        foreach (var text in rules.SelectMany(static rule => new[] { rule.Title.ToString(), rule.MessageFormat.ToString() }))
        {
            text.ShouldNotContain("Orleans", Case.Insensitive);
            text.ShouldNotContain("grain", Case.Insensitive);
        }
    }

    [Fact]
    public void Each_rule_has_an_id_of_its_own()
    {
        Rules(typeof(CrumbDiagnostics), typeof(OrleansDiagnostics)).Select(static rule => rule.Id).ShouldBeUnique();
    }

    private static DiagnosticDescriptor[] Rules(params Type[] types)
    {
        return types
            .SelectMany(static type => type.GetFields(BindingFlags.Public | BindingFlags.Static))
            .Select(static field => field.GetValue(null))
            .OfType<DiagnosticDescriptor>()
            .ToArray();
    }
}
