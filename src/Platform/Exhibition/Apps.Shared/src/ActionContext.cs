namespace _42.Platform.Exhibition.Apps.Shared;

// What an action works with: the tenant, which is active, its settings as the application read them, the visitor's
// state in the tenant (the empty state before the first action), and the time. An action is a plain function of these
// and its input. It runs alone for the whole application, so it does no waiting of its own.
public sealed class ActionContext<TSettings, TState>
    where TSettings : class
    where TState : class
{
    internal ActionContext(Tenant tenant, CommonSettings common, TSettings settings, TState state, DateTimeOffset now)
    {
        Tenant = tenant;
        Common = common;
        Settings = settings;
        State = state;
        Now = now;
    }

    public Tenant Tenant { get; }

    // application, branding, support and features.
    public CommonSettings Common { get; }

    public TSettings Settings { get; }

    public TState State { get; }

    public DateTimeOffset Now { get; }

    // result: a record, written as the settings are: a member that is null is absent. state: the visitor's new state.
    public ActionOutcome<TState> Done(object result, TState state)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(state);

        return new ActionOutcome<TState>.Done(result, state);
    }

    // reason: a fixed text of the application, which the visitor reads. Never a part of the input.
    public ActionOutcome<TState> Refused(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        return new ActionOutcome<TState>.Refused(reason);
    }

    // detail: a fixed text that says what the action takes. Never a part of the input.
    public ActionOutcome<TState> Invalid(string detail)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(detail);

        return new ActionOutcome<TState>.Invalid(detail);
    }
}
