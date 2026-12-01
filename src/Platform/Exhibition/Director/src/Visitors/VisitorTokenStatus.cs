namespace _42.Platform.Exhibition.Director.Visitors;

internal enum VisitorTokenStatus
{
    // The token is a person's token of the 2S Platform.
    Valid,

    // The token is not accepted. Why, is for the log only.
    Refused,

    // The keys that sign the tokens could not be read, so nothing can be said about the token.
    KeysUnavailable,
}
