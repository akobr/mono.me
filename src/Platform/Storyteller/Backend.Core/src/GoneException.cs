namespace _42.Platform.Storyteller;

// What the request continues from is gone for good, such as a resume token whose events expired. The API answers it
// with 410: the client starts again from the current state instead of retrying.
public sealed class GoneException(string message, string errorCode)
    : StorytellerException(message, errorCode);
