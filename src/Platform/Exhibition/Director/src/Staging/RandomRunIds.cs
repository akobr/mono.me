namespace _42.Platform.Exhibition.Director.Staging;

// An id nobody can guess: only its holder asks for the restore of a run, and the token still decides.
internal sealed class RandomRunIds : IRunIds
{
    public string Next()
    {
        return Guid.NewGuid().ToString("N");
    }
}
