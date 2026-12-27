namespace _42.Crumble;

[AttributeUsage(AttributeTargets.Method, Inherited = false, AllowMultiple = true)]
public sealed class VolumeEventAttribute : EventAttribute
{
    public string? VolumeKey { get; set; }

    public string? PathFilter { get; set; }
}
