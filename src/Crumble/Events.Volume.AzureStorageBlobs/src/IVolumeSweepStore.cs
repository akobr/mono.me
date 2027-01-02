namespace _42.Crumble;

/// <summary>Where the host keeps the position of one volume.</summary>
internal interface IVolumeSweepStore
{
    /// <summary>
    /// The position in memory, or <see langword="null"/> before the first start. It is set before it is written, so it can be
    /// ahead of the storage.
    /// </summary>
    VolumePosition? Position { get; set; }

    /// <summary>Writes <see cref="Position"/> into the storage.</summary>
    Task WriteAsync();
}
