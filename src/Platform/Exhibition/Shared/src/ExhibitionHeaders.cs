namespace _42.Platform.Exhibition.Shared;

// The request headers of the exhibition's own, in one place: CORS allows what the SPA sends.
public static class ExhibitionHeaders
{
    // The visitor's session, a GUID that the SPA makes. The applications key a visitor's state by it.
    public const string Session = "X-Exhibition-Session";
}
