namespace _42.Crumble;

/// <summary>Reads and writes the entities of a volume, whatever store is behind it.</summary>
/// <remarks>
/// <para>
/// A path is the name of an entity in the volume, with <c>/</c> between its parts: <c>in/2026/a.txt</c>. It is taken as it
/// is, so a path from a volume event or from <see cref="GetItems"/> opens its own entity. The context key of the crumb
/// does not change it. A path that would lead somewhere else is an <see cref="ArgumentException"/>: one with a <c>\</c>, or
/// with a part that ends with a <c>.</c>, such as <c>..</c>. A store can refuse more names. In a folder each part must be a
/// name that Windows and Linux have in common, so without a <c>:</c> or an empty part.
/// </para>
/// <para>
/// A crumb gets a client for the volume that started its chain of crumbs, or else for the volume <c>default</c>. A crumb
/// that needs a certain volume or folder takes an <see cref="IVolumeClient{TContext}"/>. A client belongs to its crumb: do
/// not keep it in a singleton, or in a grain that is not a crumb. Such a grain would work in the wrong volume, so it lets a
/// crumb do the work.
/// </para>
/// </remarks>
public interface IVolumeClient
{
    /// <summary>Opens the content of an entity. The stream can seek.</summary>
    /// <returns>
    /// The content, or <see langword="null"/> when the entity does not exist. A volume that does not exist is an exception.
    /// The content is of one version: when somebody replaces the entity while it is read, the reader gets the rest of the old
    /// version or an exception, never a mix. That holds for <see cref="WriteContent"/>, but not for another program that
    /// changes a file in its place.
    /// </returns>
    Task<Stream?> GetContent(string path, CancellationToken cancellationToken = default);

    /// <summary>Writes the content from its current position to its end, and replaces an entity that is there.</summary>
    /// <remarks>
    /// A stream that can seek, is not empty and stands at its end is an <see cref="ArgumentException"/>: most likely it was
    /// written and not set back to its start. An empty stream writes an empty entity.
    /// </remarks>
    Task WriteContent(string path, Stream content, CancellationToken cancellationToken = default);

    /// <summary>Reads an entity that is JSON.</summary>
    /// <returns>
    /// The model, or its default when the entity does not exist. For a value type ask for a nullable one, such as
    /// <c>GetModel&lt;int?&gt;</c>, to tell a missing entity from a zero. An entity that is not the JSON of the model is an
    /// exception. So is one with the JSON value <c>null</c>, unless the type has a value for it, as <c>JsonElement</c> does.
    /// </returns>
    Task<TModel?> GetModel<TModel>(string path, CancellationToken cancellationToken = default);

    /// <summary>Writes a model as JSON, and replaces an entity that is there. The model must not be <see langword="null"/>.</summary>
    Task WriteModel<TModel>(string path, TModel model, CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists the paths of all entities that start with a text, in all folders below: <c>in/</c> is a folder, <c>in</c> also
    /// finds <c>inbox/a.txt</c>, and an empty text finds everything. The last part of the text can end with a dot, because it
    /// is only the beginning of a name.
    /// </summary>
    IAsyncEnumerable<string> GetItems(string path, CancellationToken cancellationToken = default);
}

/// <summary>An <see cref="IVolumeClient"/> for the volume and the folder of a <typeparamref name="TContext"/>.</summary>
/// <typeparam name="TContext">Comes from the services of the crumb, or is created with them when it is not registered.</typeparam>
public interface IVolumeClient<TContext> : IVolumeClient
    where TContext : IVolumeContext
{
    // no member
}
