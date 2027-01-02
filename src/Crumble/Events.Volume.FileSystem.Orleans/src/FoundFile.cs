namespace _42.Crumble;

/// <summary>A file that starts crumbs.</summary>
/// <param name="Folder">The path of its folder, as in <see cref="KnownFiles"/>.</param>
/// <param name="Name">The name of the file.</param>
/// <param name="Stamp">What is known of the file once its crumbs have started.</param>
/// <param name="Crumbs">The crumbs, at least one.</param>
internal sealed record FoundFile(string Folder, string Name, ulong Stamp, VolumeCrumb[] Crumbs)
{
    public string Path => Folder + Name;
}
