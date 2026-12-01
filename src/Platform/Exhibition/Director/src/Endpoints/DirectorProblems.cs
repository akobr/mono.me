using _42.Platform.Exhibition.Director.Hosting;
using _42.Platform.Exhibition.Director.Staging;
using _42.Platform.Exhibition.Shared;

namespace _42.Platform.Exhibition.Director.Endpoints;

// The problems of the Director: a status, a code and a fixed text each. Nothing of a token, of the platform's answer
// or of an exception is ever part of one.
internal static class DirectorProblems
{
    // The member of a StageBusy problem that carries the stage, as GET /api/stage answers it.
    public const string StageMember = "stage";

    public static IResult Unauthorized()
    {
        return ExhibitionProblem.Result(StatusCodes.Status401Unauthorized, DirectorErrorCodes.Unauthorized, "Sign in first. The stage door has a list.");
    }

    public static IResult SignInUnavailable()
    {
        return ExhibitionProblem.Result(
            StatusCodes.Status503ServiceUnavailable,
            ExhibitionErrorCodes.PlatformUnavailable,
            "The Director cannot check who you are right now. Try again in a moment.");
    }

    public static IResult InvalidInput()
    {
        return ExhibitionProblem.Result(StatusCodes.Status400BadRequest, DirectorErrorCodes.InvalidInput, "Name a scenario: { \"scenario\": \"kaboom\" }.");
    }

    public static IResult ScenarioNotFound()
    {
        return ExhibitionProblem.Result(StatusCodes.Status404NotFound, DirectorErrorCodes.ScenarioNotFound, "The catalog is short, and that scenario is not in it.");
    }

    public static IResult PlatformUnavailable(string? detail)
    {
        return ExhibitionProblem.Result(StatusCodes.Status503ServiceUnavailable, ExhibitionErrorCodes.PlatformUnavailable, detail ?? StageTexts.NoMachine);
    }

    public static IResult StageBusy(StageView stage)
    {
        var detail = stage.State == StageState.Preparing
            ? "The stage is still being set. Give it a moment."
            : "Another scenario is on stage. One anvil at a time.";

        return ExhibitionProblem.Result(
            StatusCodes.Status409Conflict,
            DirectorErrorCodes.StageBusy,
            detail,
            new Dictionary<string, object?> { [StageMember] = stage });
    }

    public static IResult ScenarioUnavailable(string? detail)
    {
        return ExhibitionProblem.Result(StatusCodes.Status409Conflict, DirectorErrorCodes.ScenarioUnavailable, detail ?? StageTexts.Resting);
    }

    public static IResult Limited(LimitRefusal limit)
    {
        var detail = limit.Code switch
        {
            DirectorErrorCodes.TooSoon => "The stage needs a breath between two runs.",
            DirectorErrorCodes.VisitorLimit => "That is enough drama from you for this hour.",
            DirectorErrorCodes.ScenarioLimit => "This scenario has had its share of today. The others are still fresh.",
            _ => "The stage is closed for today. Even anvils need rest.",
        };

        return ExhibitionProblem.TooManyRequests(limit.Code, detail, limit.RetryAfter);
    }

    public static IResult NotYours()
    {
        return ExhibitionProblem.Result(StatusCodes.Status403Forbidden, DirectorErrorCodes.NotYours, "That run is somebody else's. Only they can put it back early.");
    }

    public static IResult RunNotApplied()
    {
        return ExhibitionProblem.Result(StatusCodes.Status409Conflict, DirectorErrorCodes.RunNotApplied, "That run is not waiting on stage, so there is nothing to put back.");
    }
}
