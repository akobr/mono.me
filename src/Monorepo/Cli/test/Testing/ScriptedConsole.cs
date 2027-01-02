using System.ComponentModel.DataAnnotations;
using _42.CLI.Toolkit.Output;
using Alba.CsConsoleFormat;
using McMaster.Extensions.CommandLineUtils;
using Moq;
using Sharprompt;
using ShellProgressBar;

// The interface of the toolkit does not repeat the constraint of Sharprompt.
#pragma warning disable CS8714

namespace _42.Monorepo.Cli.UnitTests.Testing;

/// <summary>
/// A console that answers the questions from a script and keeps the output.
/// </summary>
internal sealed class ScriptedConsole : IExtendedConsole
{
    /// <summary>
    /// The answer of a user who only presses Enter.
    /// </summary>
    public const string ENTER = "";

    private readonly Queue<(string Question, string Answer)> _script;
    private readonly StringWriter _output = new();
    private readonly StringWriter _errors = new();

    /// <param name="script">A part of each question in the expected order, and its answer.</param>
    public ScriptedConsole(params (string Question, string Answer)[] script)
    {
        _script = new(script);
        Console = Mock.Of<IConsole>(console => console.Out == _output && console.Error == _errors);
    }

    public IConsole Console { get; }

    public IConsoleTheme Theme { get; set; } = new ConsoleTheme();

    public bool HasMainProgressBar => false;

    public string Output => _output.ToString().ReplaceLineEndings("\n");

    public string Errors => _errors.ToString().ReplaceLineEndings("\n");

    /// <summary>
    /// Gets the messages about refused answers.
    /// </summary>
    public List<string> Refusals { get; } = [];

    public IEnumerable<string> UnansweredQuestions => _script.Select(step => step.Question);

    /// <summary>
    /// Creates a console as a pipeline has it: without a terminal, and without an answer to any question.
    /// </summary>
    public static ScriptedConsole CreateWithoutTerminal(bool isInputRedirected = true, bool isOutputRedirected = true)
    {
        var console = new ScriptedConsole();
        var mock = Mock.Get(console.Console);
        mock.SetupGet(instance => instance.IsInputRedirected).Returns(isInputRedirected);
        mock.SetupGet(instance => instance.IsOutputRedirected).Returns(isOutputRedirected);
        return console;
    }

    public T Input<T>(InputOptions<T> options)
    {
        while (true)
        {
            var answer = Answer(options.Message, options.DefaultValue);
            var value = answer == ENTER ? options.DefaultValue : answer;

            // As the real prompt: an answer that a validator refuses is asked again.
            var refusal = options.Validators
                .Select(validator => validator(value!))
                .FirstOrDefault(result => result != ValidationResult.Success);

            if (refusal is null)
            {
                return (T)value!;
            }

            Refusals.Add(refusal.ErrorMessage!);
        }
    }

    public bool Confirm(ConfirmOptions options)
    {
        var answer = Answer(options.Message, options.DefaultValue);
        return answer == ENTER ? options.DefaultValue ?? false : answer == "y";
    }

    public T Select<T>(SelectOptions<T> options)
    {
        var answer = Answer(options.Message, options.DefaultValue);
        return answer == ENTER ? (T)options.DefaultValue! : options.Items.Single(item => Equals(item, answer));
    }

    public string Password(PasswordOptions options) => throw new NotSupportedException();

    public IEnumerable<T> List<T>(ListOptions<T> options) => throw new NotSupportedException();

    public IEnumerable<T> MultiSelect<T>(MultiSelectOptions<T> options) => throw new NotSupportedException();

    public void Write(params object[] elements) => WriteElements(elements);

    public void WriteLine(params object[] elements)
    {
        WriteElements(elements);
        _output.WriteLine();
    }

    public void WriteTree<T>(IComposition<T> root, Func<T, string> nodeRenderFunction) => _output.WriteLine(nodeRenderFunction(root.Content));

    /// <summary>
    /// Writes a line per node, without the lines of the tree.
    /// </summary>
    public void WriteTree<T>(IComposition<T> root, Func<T, IConsoleOutput> nodeRenderFunction)
    {
        nodeRenderFunction(root.Content).WriteTo(this);
        _output.WriteLine();

        foreach (var child in root.Children)
        {
            WriteTree(child, nodeRenderFunction);
        }
    }

    public void WriteTable<T>(IEnumerable<T> rows, Func<T, IEnumerable<Cell>> rowRenderFunction, IEnumerable<IHeaderColumn>? headers = null)
    {
    }

    public void Write(Document document) => WriteExactDocument(document);

    public void WriteExactDocument(Document document) => WriteElements(document.Children);

    public IProgressBar? GetMainProgressBar() => null;

    public IProgressBar StartProgressBar(string message, ProgressBarOptions? options = null) => throw new NotSupportedException();

    public void EndMainProgressBar()
    {
    }

    private string Answer(string question, object? defaultValue)
    {
        _output.WriteLine($"? {question} ({defaultValue})");

        return _script.TryDequeue(out var step) && question.Contains(step.Question)
            ? step.Answer
            : throw new InvalidOperationException($"Not in the script: '{question}', expected '{step.Question}'. Output:\n{Output}");
    }

    private void WriteElements(System.Collections.IEnumerable elements)
    {
        foreach (var element in elements)
        {
            switch (element)
            {
                case string text:
                    _output.Write(text);
                    break;

                case Span span:
                    _output.Write(span.Text);
                    WriteElements(span.Children);
                    break;

                case System.Collections.IEnumerable nested:
                    WriteElements(nested);
                    break;
            }
        }
    }
}
