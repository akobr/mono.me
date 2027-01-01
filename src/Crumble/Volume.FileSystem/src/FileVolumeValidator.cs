using System.IO.Abstractions;
using Microsoft.Extensions.Options;

namespace _42.Crumble;

/// <summary>Stops the start of a host whose volumes would depend on its current directory.</summary>
internal sealed class FileVolumeValidator(IFileSystem fileSystem) : IValidateOptions<VolumeMap>
{
    private static readonly string[] DeviceStarts = [@"\\?\", @"\\.\", @"\??\"];

    public ValidateOptionsResult Validate(string? name, VolumeMap options)
    {
        var failures = options.Volumes
            .Where(volume => volume.Store == FileStorage.StoreName && !IsFullPath(volume.Folder))
            .Select(static volume => $"The folder '{volume.Folder}' of the volume '{volume.VolumeKey}' must be a full path, such as '/data/scans' or 'C:\\data\\scans'.")
            .ToArray();

        return failures.Length > 0 ? ValidateOptionsResult.Fail(failures) : ValidateOptionsResult.Success;
    }

    /// <remarks>Windows does not resolve a path that starts like the one of a device, so a file could be opened by another name.</remarks>
    private bool IsFullPath(string? folder)
    {
        return fileSystem.Path.IsPathFullyQualified(folder ?? string.Empty)
            && !(fileSystem.Path.DirectorySeparatorChar == '\\' && DeviceStarts.Any(folder!.Replace('/', '\\').StartsWith));
    }
}
