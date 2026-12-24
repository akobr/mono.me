using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

namespace _42.Crumble.Runtime.Orleans.UnitTests;

public class ActionRegistryTests
{
    [Fact]
    public void Triggers_of_the_same_types_stay_in_the_order_they_were_registered()
    {
        using var services = CreateServices(
            static options => options.RegisterAction(Model<TimeActionAttribute, DateTime>("first")),
            static options => options.RegisterAction(Model<TimeActionAttribute, DateTime>("second")));

        KeysOf<TimeActionAttribute, DateTime>(services).ShouldBe(["first", "second"]);
    }

    [Fact]
    public void Triggers_are_apart_by_their_kind_and_by_their_input()
    {
        using var services = CreateServices(
            static options => options
                .RegisterAction(Model<MessageActionAttribute, MessageModel>("model"))
                .RegisterAction(Model<MessageActionAttribute, string>("text"))
                .RegisterAction(Model<VolumeActionAttribute, string>("path")));

        KeysOf<MessageActionAttribute, MessageModel>(services).ShouldBe(["model"]);
        KeysOf<MessageActionAttribute, string>(services).ShouldBe(["text"]);
        KeysOf<VolumeActionAttribute, string>(services).ShouldBe(["path"]);
        KeysOf<VolumeActionAttribute, MessageModel>(services).ShouldBeEmpty();
        KeysOf<TimeActionAttribute, DateTime>(services).ShouldBeEmpty();
    }

    [Fact]
    public void A_trigger_registered_at_run_time_joins_the_declared_ones()
    {
        using var services = CreateServices(static options => options.RegisterAction(Model<TimeActionAttribute, DateTime>("declared")));

        services.GetRequiredService<IActionRegistry>().RegisterAction(Model<TimeActionAttribute, DateTime>("added"));

        KeysOf<TimeActionAttribute, DateTime>(services).ShouldBe(["declared", "added"]);
    }

    private static ServiceProvider CreateServices(params Action<ActionRegistryOptions>[] libraries)
    {
        var services = new ServiceCollection().AddCrumble();

        foreach (var library in libraries)
        {
            services.Configure(library);
        }

        return services.BuildServiceProvider(validateScopes: true);
    }

    private static ActionModel<TAction, TInput> Model<TAction, TInput>(string crumbKey)
        where TAction : ActionAttribute
    {
        return new() { CrumbKey = crumbKey };
    }

    private static IEnumerable<string> KeysOf<TAction, TInput>(IServiceProvider services)
        where TAction : ActionAttribute
    {
        return services.GetRequiredService<IActionRegistry>().GetActions<TAction, TInput>().Select(static model => model.CrumbKey);
    }
}
