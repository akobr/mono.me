using System.Net;

using _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;

namespace _42.Platform.Exhibition.Apps.Social.UnitTests;

// The choices of GET /api/app: the five canned messages, so the SPA offers what the application takes and keeps no
// copy of the list.
public class ChoicesTests
{
    private const string Rude = "Which nincompoop parked a submarine in my spot again?";
    private const string Masked = "Which ********** parked a submarine in my spot again?";

    [Fact]
    public async Task TheApp_PublishesTheFiveMessages_InTheOrderOfTheList()
    {
        await using var host = await SocialHost.StartAsync();

        var app = await host.GetAsync("/api/app");

        app.Status.ShouldBe(HttpStatusCode.OK);
        app.Json.EnumerateObject().Select(member => member.Name).ShouldBe(["app", "solution", "stage", "refresh", "choices", "now"]);

        var choices = app.Json.GetProperty("choices");
        choices.EnumerateObject().Select(member => member.Name).ShouldBe(["messages"]);

        var messages = choices.GetProperty("messages").EnumerateArray().ToList();
        messages.ShouldAllBe(message => message.EnumerateObject().Select(member => member.Name).SequenceEqual(new[] { "id", "text", "rude" }));
        messages.Select(message => message.GetProperty("id").GetString()).ShouldBe(CannedMessages.All.Select(message => message.Id));
        messages.Select(message => message.GetProperty("text").GetString()).ShouldBe(CannedMessages.All.Select(message => message.Text));
        messages.Select(message => message.GetProperty("rude").GetBoolean()).ShouldBe([false, false, false, true, false]);
    }

    // The exact text of the first one, as the SPA reads it.
    [Fact]
    public async Task AChoice_IsTheIdTheTextAndWhetherItIsRude()
    {
        await using var host = await SocialHost.StartAsync();

        var app = await host.GetAsync("/api/app");

        app.Json.GetProperty("choices").GetProperty("messages")[0].GetRawText().ShouldBe(
            """{"id":"cookies","text":"Good morning, Cypress Creek! There are fresh cookies in the kitchen. Take two.","rude":false}""");
    }

    // The rude line is the application's own cartoon and nothing a visitor typed, so the list shows it as written,
    // whatever the filter of a channel says. The channel masks it when it is posted.
    [Fact]
    public async Task TheRudeMessage_IsOfferedAsWritten_AndMaskedOnlyWhenAChannelPostsIt()
    {
        await using var host = await SocialHost.StartAsync();

        var app = await host.GetAsync("/api/app");
        var posted = await host.PostAsync(SocialHost.Messages(SocialHost.DoomsdayUx), new { message = CannedMessages.Submarine }, Guid.NewGuid());

        var offered = app.Json.GetProperty("choices").GetProperty("messages").EnumerateArray().Single(message => message.GetProperty("rude").GetBoolean());
        offered.GetProperty("id").GetString().ShouldBe(CannedMessages.Submarine);
        offered.GetProperty("text").GetString().ShouldBe(Rude);
        posted.Json.GetProperty("result").GetProperty("text").GetString().ShouldBe(Masked);
    }

    // What the list offers is what the action takes: the id posts the message, and its text is the offered one unless
    // the filter worked on it.
    [Fact]
    public async Task EveryOfferedMessage_IsOneThatAChannelTakes()
    {
        await using var host = await SocialHost.StartAsync();
        var session = Guid.NewGuid();

        var app = await host.GetAsync("/api/app");

        foreach (var offered in app.Json.GetProperty("choices").GetProperty("messages").EnumerateArray())
        {
            var id = offered.GetProperty("id").GetString();
            var answer = await host.PostAsync(SocialHost.Messages(SocialHost.TalentAcquisition), new { message = id }, session);

            answer.Status.ShouldBe(HttpStatusCode.OK);
            answer.Json.GetProperty("outcome").GetString().ShouldBe("Done");

            var result = answer.Json.GetProperty("result");
            result.GetProperty("id").GetString().ShouldBe(id);
            result.GetProperty("masked").GetBoolean().ShouldBe(offered.GetProperty("rude").GetBoolean());
            (result.GetProperty("text").GetString() == offered.GetProperty("text").GetString()).ShouldBe(!offered.GetProperty("rude").GetBoolean());
        }
    }

    // The choices are the application's, not a tenant's: a filter that is switched off changes no text and no flag.
    [Fact]
    public async Task TheChoices_StayAsTheyAre_WhenTheConfigurationChanges()
    {
        await using var host = await SocialHost.StartAsync();
        var before = (await host.GetAsync("/api/app")).Json.GetProperty("choices").GetRawText();

        host.Stage.PatchConfiguration(SocialHost.Solution, SocialHost.Replace("/social/moderation/profanityFilter", false));
        host.Stage.PatchConfiguration(SocialHost.Solution, SocialHost.Replace("/social/messages/maxLength", 60));
        host.Advance(ExhibitionAppHost.PastIdle);

        (await host.GetAsync("/api/app")).Json.GetProperty("choices").GetRawText().ShouldBe(before);
    }

    [Fact]
    public void TheApplication_OffersItsListOfMessages_AndMarksTheOneTheFilterWorksOn()
    {
        var choices = new SocialApp().Choices.ShouldBeOfType<SocialChoices>();

        choices.Messages.Select(message => (message.Id, message.Text)).ShouldBe(CannedMessages.All.Select(message => (message.Id, message.Text)));
        choices.Messages.Where(message => message.Rude).Select(message => message.Id).ShouldBe([CannedMessages.Submarine]);
        choices.Messages.ShouldAllBe(message => message.Rude == (ProfanityFilter.Apply(message.Text) != message.Text));
    }

    [Theory]
    [InlineData("You nincompoop!", true)]
    [InlineData("NINCOMPOOP", true)]
    [InlineData("A perfectly friendly ultimatum.", false)]
    [InlineData("", false)]
    public void AText_IsRude_WhenTheFilterHasWorkToDoOnIt(string text, bool rude)
    {
        ProfanityFilter.IsRude(text).ShouldBe(rude);
        (ProfanityFilter.Apply(text) != text).ShouldBe(rude);
    }
}
