namespace _42.Crumble;

public class ActionRegistryOptions : IActionRegister
{
    public IActionRegister RegisterAction<TAction, TInput>(ActionModel<TAction, TInput> model)
        where TAction : ActionAttribute
    {
        var actionType = typeof(TAction);
        var inputType = typeof(TInput);

        if (!Actions.TryGetValue(actionType, out var byActionType))
        {
            byActionType = new();
            Actions.Add(actionType, byActionType);
        }

        if (!byActionType.TryGetValue(inputType, out var byInputType))
        {
            byInputType = [];
            byActionType.Add(inputType, byInputType);
        }

        // AddCrumbs() may run twice for one library, as for the crumbs themselves
        if (!byInputType.Contains(model))
        {
            byInputType.Add(model);
        }

        return this;
    }

    internal Dictionary<Type, Dictionary<Type, List<object>>> Actions { get; } = new();
}
