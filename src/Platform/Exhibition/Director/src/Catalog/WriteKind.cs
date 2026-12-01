namespace _42.Platform.Exhibition.Director.Catalog;

// What a write of a scenario is, by the call of the platform that makes it.
public enum WriteKind
{
    // PATCH configuration/{key}: a JSON Patch of replace operations over the annotation's own document.
    ConfigurationPatch,

    // PATCH annotations/{key}: a merge patch of Values, IsDisabled or ExpiresAt.
    AnnotationPatch,

    // PUT key-values/{key}: the value and the content type of a public pair.
    KeyValueSet,
}
