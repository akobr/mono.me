using System;
using _42.CLI.Toolkit.Output;

namespace _42.Platform.Cli.Commands.Views;

// The view of 'sform story views create', 'delete' and 'restore' is their argument; the project comes from the context
// (-p, STORYTELLER_PROJECT or the default project). -v, which every context command has, may name the same view, never
// another one: a delete must not hit a view the person did not mean.
internal static class ViewArguments
{
    public static bool TryRead(IExtendedConsole console, string? argument, string? viewOption, string command, out string view)
    {
        view = argument?.Trim() ?? string.Empty;

        if (view.Length == 0)
        {
            console.WriteImportant($"Name the view: sform story views {command} <view>.");
            return false;
        }

        if (!string.IsNullOrWhiteSpace(viewOption) && !string.Equals(viewOption.Trim(), view, StringComparison.OrdinalIgnoreCase))
        {
            console.WriteImportant($"-v names the view '{viewOption.Trim()}' and the argument '{view}'; name the view once, as the argument.");
            return false;
        }

        return true;
    }

    public static bool IsDefault(string view)
    {
        return string.Equals(view, Platform.Storyteller.Constants.DefaultViewName, StringComparison.OrdinalIgnoreCase);
    }
}
