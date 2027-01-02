using Microsoft.Extensions.DependencyInjection;

namespace _42.Crumble.InProcess;

/// <summary>
/// The events of this host. It has no clock, queue or volume: a test says what happened, and the crumbs of it start as on a
/// host that has a scheduler or a polling of its own. It has no path filter, and no span or metric.
/// </summary>
public sealed class InProcessEvents(IEventRegistry registry, IServiceProvider services)
{
    public Task RaiseTime(DateTime dueUtc)
    {
        return Raise<TimeEventAttribute, DateTime>(
            static _ => true,
            (context, model) => context.SetEvent(EventKeys.Time, model.CrumbKey, $"{dueUtc:O}"),
            dueUtc);
    }

    public Task RaiseMessage(string queueKey, MessageModel message)
    {
        return Raise<MessageEventAttribute, MessageModel>(
            model => (model.Event.QueueKey ?? EventKeys.DefaultQueueKey) == queueKey,
            (context, _) => context.SetEvent(EventKeys.Message, queueKey, message.MessageId),
            message);
    }

    public Task RaiseVolume(string volumeKey, string path)
    {
        return Raise<VolumeEventAttribute, string>(
            model => (model.Event.VolumeKey ?? VolumeKeys.Default) == volumeKey,
            (context, _) =>
            {
                context.SetEvent(EventKeys.Volume, volumeKey, path);
                context.Properties[VolumeKeys.PropertyName] = volumeKey;
            },
            path);
    }

    private Task Raise<TEvent, TInput>(
        Func<EventModel<TEvent, TInput>, bool> isMeant,
        Action<ICrumbExecutionContext, EventModel<TEvent, TInput>> setEvent,
        TInput input)
        where TEvent : EventAttribute
    {
        // a crumb that has several events for the same message or entity runs once for it
        var models = registry.GetEvents<TEvent, TInput>().Where(isMeant).DistinctBy(static model => model.CrumbKey);

        return Task.WhenAll(models.Select(async model =>
        {
            var context = new CrumbExecutionContext();
            setEvent(context, model);
            using var running = RunningCrumbContext.Enter(context);
            await using var scope = services.CreateAsyncScope();
            await model.Executor(scope.ServiceProvider, input);
        }));
    }
}
