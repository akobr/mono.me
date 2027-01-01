using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;

namespace _42.Crumble.Volume.FileSystem.UnitTests;

public class MockClientTests : FileClientTests
{
    private readonly MockFileSystem _files = new();

    public MockClientTests()
    {
        Folder = _files.Path.GetFullPath("/data/scans");
        _files.AddDirectory(Folder);
    }

    protected override string Folder { get; }

    protected override IFileSystem FileSystem => _files;
}
