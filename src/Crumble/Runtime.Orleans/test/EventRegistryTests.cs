using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

namespace _42.Crumble.Runtime.Orleans.UnitTests;

public class EventRegistryTests
{
    [Fact]
    public void Triggers_of_the_same_types_stay_in_the_order_they_were_registered()
    {
        using var services = CreateServices(
            static options => options.RegisterEvent(Model<TimeEventAttribute, DateTime>("first")),
            static options => options.RegisterEvent(Model<TimeEventAttribute, DateTime>("second")));

        KeysOf<TimeEventAttribute, DateTime>(services).ShouldBe(["first", "second"]);
    }

    [Fact]
    public void Triggers_are_apart_by_their_kind_and_by_their_input()
    {
        using var services = CreateServices(
            static options => options
                .RegisterEvent(Model<MessageEventAttribute, MessageModel>("model"))
                .RegisterEvent(Model<MessageEventAttribute, string>("text"))
                .RegisterEvent(Model<VolumeEventAttribute, string>("path")));

        KeysOf<MessageEventAttribute, MessageModel>(services).ShouldBe(["model"]);
        KeysOf<MessageEventAttribute, string>(services).ShouldBe(["text"]);
        KeysOf<VolumeEventAttribute, string>(services).ShouldBe(["path"]);
        KeysOf<VolumeEventAttribute, MessageModel>(services).ShouldBeEmpty();
        KeysOf<TimeEventAttribute, DateTime>(services).ShouldBeEmpty();
    }

    [Fact]
    public void A_trigger_registered_at_run_time_joins_the_declared_ones()
    {
        using var services = CreateServices(static options => options.RegisterEvent(Model<TimeEventAttribute, DateTime>("declared")));

        services.GetRequiredService<IEventRegistry>().RegisterEvent(Model<TimeEventAttribute, DateTime>("added"));

        KeysOf<TimeEventAttribute, DateTime>(services).ShouldBe(["declared", "added"]);
    }

    private static ServiceProvider CreateServices(params Action<EventRegistryOptions>[] libraries)
    {
        var services = new ServiceCollection().AddCrumble();

        foreach (var library in libraries)
        {
            services.Configure(library);
        }

        return services.BuildServiceProvider(validateScopes: true);
    }

    private static EventModel<TEvent, TInput> Model<TEvent, TInput>(string crumbKey)
        where TEvent : EventAttribute
    {
        return new() { CrumbKey = crumbKey };
    }

    private static IEnumerable<string> KeysOf<TEvent, TInput>(IServiceProvider services)
        where TEvent : EventAttribute
    {
        return services.GetRequiredService<IEventRegistry>().GetEvents<TEvent, TInput>().Select(static model => model.CrumbKey);
    }
}
