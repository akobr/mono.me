namespace _42.Platform.Exhibition.Apps.Shared;

// How an action ended. An action makes one with Done, Refused or Invalid of its context.
public abstract class ActionOutcome<TState>
    where TState : class
{
    private ActionOutcome()
    {
    }

    // The action happened: its result, and the visitor's new state.
    public sealed class Done : ActionOutcome<TState>
    {
        internal Done(object result, TState state)
        {
            Result = result;
            State = state;
        }

        public object Result { get; }

        public TState State { get; }
    }

    // The configuration says no: a feature that is off, a limit that is reached. Not an error, and nothing changes.
    public sealed class Refused : ActionOutcome<TState>
    {
        internal Refused(string reason)
        {
            Reason = reason;
        }

        public string Reason { get; }
    }

    // The input is not one of the fixed values that the action takes: 400 InvalidInput.
    public sealed class Invalid : ActionOutcome<TState>
    {
        internal Invalid(string detail)
        {
            Detail = detail;
        }

        public string Detail { get; }
    }
}
