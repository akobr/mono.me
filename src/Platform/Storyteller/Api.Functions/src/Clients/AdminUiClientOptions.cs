namespace _42.Platform.Storyteller.Api.Clients;

// The settings of the admin UI: those of every client and its own.
public class AdminUiClientOptions : ClientOptions
{
    // true or false; blank says nothing. A text, because a value that the binder can't convert would throw instead of
    // failing the validation, and only that is answered with a 503 while the document is rolled back.
    public string? ShowNotOffered { get; set; }
}
