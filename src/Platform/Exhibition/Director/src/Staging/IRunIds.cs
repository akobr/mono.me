namespace _42.Platform.Exhibition.Director.Staging;

// The ids of runs. The SPA follows a run by its id, and puts its own run back by it.
public interface IRunIds
{
    string Next();
}
