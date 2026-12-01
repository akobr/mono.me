using System;
using System.IO;
using System.IO.Abstractions;
using System.Text;
using _42.Platform.Storyteller.Transferring;
using Newtonsoft.Json.Linq;

namespace _42.Platform.Exhibition.Apps.Shared.UnitTests.Stage;

// The committed files that the tests compute: a test compares the copy in its output folder with what the code gives
// now. With EXHIBITION_WRITE_FIXTURES=1 it writes the file in the source folder instead, to be committed after a look
// at its diff. Line ends are not compared, because a checkout may change them.
public static class FixtureFiles
{
    public const string WriteVariable = "EXHIBITION_WRITE_FIXTURES";

    // The file that marks the root of the repository.
    private const string SolutionFileName = "42.mono.slnx";

    public static bool IsWriting => string.Equals(Environment.GetEnvironmentVariable(WriteVariable), "1", StringComparison.Ordinal);

    // A document as a fixture holds it, in the form of the files of an export: two spaces, LF and a final new line.
    public static string Format(JToken document)
    {
        return Encoding.UTF8.GetString(ViewDocumentJson.Serialize(document));
    }

    // Null when the fixture holds the content, otherwise what is wrong, for the message of an assertion. The paths
    // have '/' separators: outputPath from the output folder of the tests, sourcePath from the root of the repository.
    // While writing, the source file is written when it differs, and the result is always null.
    public static string? Verify(IFileSystem fileSystem, string outputPath, string sourcePath, string content)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        var expected = Normalize(content);

        if (IsWriting)
        {
            Write(fileSystem, sourcePath, expected);
            return null;
        }

        var path = Combine(fileSystem, AppContext.BaseDirectory, outputPath);

        if (!fileSystem.File.Exists(path))
        {
            return $"The fixture '{sourcePath}' is missing. Run the tests with {WriteVariable}=1, build again and commit the file.";
        }

        var actual = Normalize(fileSystem.File.ReadAllText(path));

        return string.Equals(actual, expected, StringComparison.Ordinal)
            ? null
            : $"The fixture '{sourcePath}' is not what the code gives now: {DescribeFirstDifference(actual, expected)} "
              + $"If the change is meant, run the tests with {WriteVariable}=1, build again and commit the file.";
    }

    // The folder with the solution file, from the output folder of the tests upwards.
    public static string FindRepositoryRoot(IFileSystem fileSystem)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        for (var directory = fileSystem.DirectoryInfo.New(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (fileSystem.File.Exists(fileSystem.Path.Combine(directory.FullName, SolutionFileName)))
            {
                return directory.FullName;
            }
        }

        throw new DirectoryNotFoundException($"No folder above '{AppContext.BaseDirectory}' holds {SolutionFileName}, so the fixtures cannot be written.");
    }

    private static void Write(IFileSystem fileSystem, string sourcePath, string content)
    {
        var path = Combine(fileSystem, FindRepositoryRoot(fileSystem), sourcePath);

        if (fileSystem.File.Exists(path) && string.Equals(Normalize(fileSystem.File.ReadAllText(path)), content, StringComparison.Ordinal))
        {
            return;
        }

        fileSystem.Directory.CreateDirectory(fileSystem.Path.GetDirectoryName(path)!);
        fileSystem.File.WriteAllText(path, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    private static string Combine(IFileSystem fileSystem, string root, string path)
    {
        return fileSystem.Path.Combine([root, .. path.Split('/', StringSplitOptions.RemoveEmptyEntries)]);
    }

    private static string Normalize(string text)
    {
        return text.Replace("\r\n", "\n", StringComparison.Ordinal);
    }

    private static string DescribeFirstDifference(string actual, string expected)
    {
        var actualLines = actual.Split('\n');
        var expectedLines = expected.Split('\n');

        for (var index = 0; index < Math.Max(actualLines.Length, expectedLines.Length); index++)
        {
            var committed = index < actualLines.Length ? actualLines[index] : null;
            var computed = index < expectedLines.Length ? expectedLines[index] : null;

            if (!string.Equals(committed, computed, StringComparison.Ordinal))
            {
                return $"line {index + 1} is '{committed?.Trim() ?? "(the end of the file)"}' in the file and '{computed?.Trim() ?? "(the end of the document)"}' now.";
            }
        }

        return "the files differ.";
    }
}
