using System.Globalization;

using _42.Platform.Exhibition.Apps.Shared;

namespace _42.Platform.Exhibition.Apps.Social;

// The social network of Fourth Wall Software: ScorpioSlack for Globex, one tenant per AppUsage of rst.social, and each
// tenant is a channel. A channel takes messages, GIFs and votes as its configuration says: the filter, the length,
// the quota and the poll.
public sealed class SocialApp : ExhibitionApp<SocialSettings, SocialState>
{
    public const string MessagesAction = "messages";
    public const string GifsAction = "gifs";
    public const string PollVotesAction = "poll-votes";

    // How many messages of a session a channel keeps.
    public const int KeptMessages = 20;

    // The two options of a poll. The question names what they stand for.
    public const string OptionA = "a";
    public const string OptionB = "b";

    private static readonly SocialState Quiet = new([], 0, new Votes(0, 0, null));

    private static readonly string NoSuchMessage =
        $"A message is one of the canned ones: {string.Join(", ", CannedMessages.All.Select(message => message.Id))}.";

    // The canned messages as the SPA offers them, in the order of the list.
    private static readonly SocialChoices Offered =
        new([.. CannedMessages.All.Select(message => new MessageChoice(message.Id, message.Text, ProfanityFilter.IsRude(message.Text)))]);

    // The parts of the settings as a document without them reads.
    private static readonly MessageSettings NoMessages = new(null, null);
    private static readonly GifSettings NoGifs = new(null, null, null, null);
    private static readonly CountdownSettings NoCountdown = new(null, null, null);
    private static readonly PollSettings NoPoll = new(null, null);

    // ISO 8601 with its zone, with or without a fraction of the second: what a browser reads as a time without a guess.
    private static readonly string[] TimeFormats = ["yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFzzz"];

    public override string Name => "social";

    // The green of Fourth Wall Software's own Social, for a Company without a brand color.
    public override string DefaultBrandColor => "#2E8B57";

    // The messages that a visitor can post, each with its text as written and whether it is the rude one. The SPA
    // offers this list, so it keeps no copy that could part from the application's.
    public override object Choices => Offered;

    // Nothing said, nothing posted and no vote, in any channel.
    public override SocialState EmptyState(Tenant tenant)
    {
        return Quiet;
    }

    // The workspace's rules come from the Solution and the Application (social.*), the channel's own from its
    // AppUsage (appUsage.*): the quota of the GIFs is the channel's, beside what the workspace says about GIFs.
    public override SocialSettings ReadSettings(Tenant tenant, ConfigurationReader configuration)
    {
        return new SocialSettings(
            configuration.String("appUsage.channel"),
            configuration.Int("appUsage.members"),
            configuration.Strings("social.channels.defaults") is { } defaults ? new ChannelSettings(defaults) : null,
            OrNothing(
                new MessageSettings(configuration.Int("social.messages.maxLength"), configuration.Int("social.messages.editWindowMinutes")),
                NoMessages),
            configuration.Bool("social.moderation.profanityFilter") is { } filter ? new ModerationSettings(filter) : null,
            OrNothing(
                new GifSettings(
                    configuration.Bool("social.gifs.enabled"),
                    configuration.String("social.gifs.rating"),
                    configuration.Strings("social.gifs.favourites"),
                    configuration.Int("appUsage.teamBuilding.gifQuotaPerDay")),
                NoGifs),
            OrNothing(
                new CountdownSettings(
                    configuration.String("social.countdown.title"),
                    ReadTime(configuration.String("social.countdown.endsAt")),
                    configuration.String("social.countdown.message")),
                NoCountdown),
            configuration.Strings("social.pinned"),
            OrNothing(new PollSettings(configuration.Bool("social.polls.enabled"), configuration.String("social.polls.question")), NoPoll),
            configuration.String("appUsage.teamBuilding.icebreaker"),
            configuration.String("social.reactions.default") is { } reaction ? new ReactionSettings(reaction) : null,
            configuration.String("lairCompliance.welcomeMessage"));
    }

    public override void MapActions(ActionMap<SocialSettings, SocialState> actions)
    {
        actions.Map<MessageRequest>(MessagesAction, PostMessage);
        actions.Map<GifRequest>(GifsAction, PostGif);
        actions.Map<PollVoteRequest>(PollVotesAction, Vote);
    }

    // A part of which the document gave nothing is no part: absent in the answer, and never an empty object.
    private static TPart? OrNothing<TPart>(TPart part, TPart nothing)
        where TPart : class
    {
        return part.Equals(nothing) ? null : part;
    }

    // The time as the document writes it, when it is one. The text is kept, not the time: the answer shows what the
    // platform resolved, and a text that is no time is no end of a countdown.
    private static string? ReadTime(string? text)
    {
        return DateTimeOffset.TryParseExact(text, TimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out _) ? text : null;
    }

    // A message is posted as the workspace allows: not longer than messages.maxLength, and with its rude word masked
    // while moderation.profanityFilter is on.
    private static ActionOutcome<SocialState> PostMessage(ActionContext<SocialSettings, SocialState> context, MessageRequest request)
    {
        // The message of the list, not the text that came: nothing a visitor sends is kept or answered.
        if (CannedMessages.Find(request.Message) is not { } canned)
        {
            return context.Invalid(NoSuchMessage);
        }

        var settings = context.Settings;

        if (settings.Messages?.MaxLength is { } maxLength && canned.Text.Length > maxLength)
        {
            return context.Refused(string.Create(
                CultureInfo.InvariantCulture,
                $"That message has {canned.Text.Length} characters, and this workspace takes {maxLength} at most. A channel is no place for a monologue."));
        }

        var text = settings.Moderation?.ProfanityFilter == true ? ProfanityFilter.Apply(canned.Text) : canned.Text;
        var masked = !string.Equals(text, canned.Text, StringComparison.Ordinal);
        var message = new Message(canned.Id, text, masked, context.Now);

        return context.Done(
            new MessageResult(canned.Id, text, masked, settings.Channel, settings.Reactions?.Default),
            context.State with { Messages = [.. context.State.Messages.TakeLast(KeptMessages - 1), message] });
    }

    // A GIF is one of the workspace's favorites, while the workspace has GIFs at all and the channel's quota of the
    // day is not used up. The quota is the channel's own, so one channel can run dry while the other posts on.
    private static ActionOutcome<SocialState> PostGif(ActionContext<SocialSettings, SocialState> context, GifRequest request)
    {
        // The favorite of the list, not the text that came.
        if (context.Settings.Gifs is not { } gifs
            || gifs.Favourites?.FirstOrDefault(item => string.Equals(item, request.Gif, StringComparison.Ordinal)) is not { } gif)
        {
            return context.Invalid("A GIF is one of gifs.favourites of this tenant's settings.");
        }

        if (gifs.Enabled == false)
        {
            return context.Refused("GIFs are switched off in this workspace. Please emote in writing.");
        }

        var posted = context.State.GifsToday;

        if (gifs.QuotaPerDay is { } quota && posted >= quota)
        {
            return context.Refused(quota <= 0
                ? string.Create(CultureInfo.InvariantCulture, $"The GIF quota of this channel is {quota} a day. No GIFs until the doomsday device ships.")
                : string.Create(CultureInfo.InvariantCulture, $"The GIF quota of this channel is {quota} a day, and you have posted {posted}. Use your words until tomorrow."));
        }

        posted++;

        return context.Done(
            new GifResult(gif, gifs.Rating, posted, gifs.QuotaPerDay, gifs.QuotaPerDay - posted),
            context.State with { GifsToday = posted });
    }

    // A session has one vote in the poll of a channel that runs one. A second vote moves it.
    private static ActionOutcome<SocialState> Vote(ActionContext<SocialSettings, SocialState> context, PollVoteRequest request)
    {
        var option = request.Option switch
        {
            OptionA => OptionA,
            OptionB => OptionB,
            _ => null,
        };

        if (option is null)
        {
            return context.Invalid("A vote takes an option: a or b.");
        }

        if (context.Settings.Poll is not { } poll)
        {
            return context.Refused("This channel runs no poll. Nobody asked, so nobody votes.");
        }

        if (poll.Enabled != true)
        {
            return context.Refused("The poll of this channel is closed. The decision was made without it.");
        }

        var previous = context.State.Votes.Mine;
        var message = previous switch
        {
            null => "Your vote is in. Hank Scorpio reads every one of them. He has people for that.",
            _ when string.Equals(previous, option, StringComparison.Ordinal) => "You voted for that already. The enthusiasm is noted.",
            _ => "Vote changed. Nobody at Globex will ask why.",
        };

        return context.Done(
            new PollVoteResult(option, previous, poll.Question, message),
            context.State with { Votes = new Votes(option == OptionA ? 1 : 0, option == OptionB ? 1 : 0, option) });
    }
}
