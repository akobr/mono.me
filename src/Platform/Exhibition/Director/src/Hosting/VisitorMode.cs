namespace _42.Platform.Exhibition.Director.Hosting;

// Who may start a run.
public enum VisitorMode
{
    // A signed-in person: the two POST routes take the access token of the 2S Platform.
    Token,

    // Every caller is one and the same visitor, without a token. For a developer's machine only.
    Open,
}
