using System.Net;
using System.Text;

using _42.Platform.Exhibition.Director.Writing;

namespace _42.Platform.Exhibition.Director.UnitTests;

// What the Director keeps of an answer of the platform. Of a schema's refusal it keeps the platform's sentence and the
// first error of the schema, because the sentence alone names neither the value nor the rule.
public class WriteRecordingHandlerTests
{
    private const string Sentence = "One or more existing configurations are not compliant with the provided schema.";
    private const string TooManyLives = "#/hr.survivalTracking.livesPerEmployee: NumberTooBig";

    // The 409 of the API for ten lives per employee (SchemaValidationErrorResponse), as its serializer writes it.
    private const string Refusal =
        """{"Errors":[{"AnnotationKey":"usg.acme.hr","ViewName":"stage","Errors":["#/hr.survivalTracking.livesPerEmployee: NumberTooBig"]}],"Message":"One or more existing configurations are not compliant with the provided schema."}""";

    [Fact]
    public async Task ASchemasRefusal_IsThePlatformsSentence_ThenTheFirstErrorOfTheSchema()
    {
        var capture = await SendAsync(409, Refusal);

        capture.Status.ShouldBe(409);
        capture.Code.ShouldBeNull();
        capture.Version.ShouldBeNull();
        capture.Message.ShouldBe($"{Sentence} {TooManyLives}");
        capture.Message.ShouldBe("One or more existing configurations are not compliant with the provided schema. #/hr.survivalTracking.livesPerEmployee: NumberTooBig");
    }

    // One error tells the visitor what a schema does. The rest of the list stays with the platform.
    [Fact]
    public async Task OfSeveralErrors_OnlyTheFirstIsKept()
    {
        var capture = await SendAsync(
            409,
            """{"Errors":[{"AnnotationKey":"usg.acme.hr","ViewName":"stage","Errors":["#/a: NumberExpected","#/b: StringExpected"]},{"AnnotationKey":"exe.acme.hr.rocket-skates","ViewName":"stage","Errors":["#/c: PropertyRequired"]}],"Message":"Not compliant."}""");

        capture.Message.ShouldBe("Not compliant. #/a: NumberExpected");
    }

    [Fact]
    public async Task ADocumentWithoutAnErrorOfItsOwn_IsPassedOver()
    {
        var capture = await SendAsync(
            409,
            """{"Errors":[{"AnnotationKey":"usg.acme.hr","ViewName":"stage","Errors":[]},{"AnnotationKey":"usg.acme.crm","ViewName":"stage","Errors":[" ","#/c: PropertyRequired"]}],"Message":"Not compliant."}""");

        capture.Message.ShouldBe("Not compliant. #/c: PropertyRequired");
    }

    [Fact]
    public async Task ARefusalWithoutASentence_IsTheErrorAlone()
    {
        var capture = await SendAsync(409, """{"Errors":[{"Errors":["#/a: NumberExpected"]}]}""");

        capture.Message.ShouldBe("#/a: NumberExpected");
    }

    // A 409 that no schema caused, and a body in which the errors are not where a schema's refusal has them: the
    // sentence alone, as before.
    [Theory]
    [InlineData("""{"Message":"The annotation is deleted.","ErrorCode":"AnnotationDeleted"}""")]
    [InlineData("""{"Message":"The annotation is deleted.","Errors":[]}""")]
    [InlineData("""{"Message":"The annotation is deleted.","Errors":null}""")]
    [InlineData("""{"Message":"The annotation is deleted.","Errors":"#/a: NumberExpected"}""")]
    [InlineData("""{"Message":"The annotation is deleted.","Errors":["#/a: NumberExpected"]}""")]
    [InlineData("""{"Message":"The annotation is deleted.","Errors":[{"AnnotationKey":"usg.acme.hr"}]}""")]
    [InlineData("""{"Message":"The annotation is deleted.","Errors":[{"Errors":"#/a: NumberExpected"}]}""")]
    [InlineData("""{"Message":"The annotation is deleted.","Errors":[{"Errors":[42,null,true,{"a":"#/a: NumberExpected"},["#/a: NumberExpected"],""," "]}]}""")]
    [InlineData("""{"Message":"The annotation is deleted.","Details":{"Errors":[{"Errors":["#/a: NumberExpected"]}]}}""")]
    [InlineData("""{"Message":"The annotation is deleted.","errors":[{"errors":["#/a: NumberExpected"]}]}""")]
    public async Task A409WithoutTheErrorsOfASchema_IsTheSentenceAlone(string body)
    {
        var capture = await SendAsync(409, body);

        capture.Message.ShouldBe("The annotation is deleted.");
    }

    // The errors of a schema come with a 409 of a write. The same members in any other answer are not a refusal.
    [Theory]
    [InlineData(200)]
    [InlineData(400)]
    [InlineData(404)]
    [InlineData(412)]
    [InlineData(422)]
    [InlineData(500)]
    public async Task TheErrors_AreReadOnlyFromA409(int status)
    {
        var capture = await SendAsync(status, Refusal);

        capture.Status.ShouldBe(status);
        capture.Message.ShouldBe(Sentence);
    }

    [Fact]
    public async Task TheWholeText_IsCutToThreeHundredCharacters()
    {
        var longError = "#/hr.survivalTracking." + new string('x', 600) + ": NumberTooBig";
        var capture = await SendAsync(409, $$"""{"Errors":[{"Errors":["{{longError}}"]}],"Message":"{{Sentence}}"}""");

        capture.Message!.Length.ShouldBe(300);
        capture.Message.ShouldStartWith($"{Sentence} #/hr.survivalTracking.xxx");
        capture.Message.ShouldEndWith("xxx");
    }

    [Fact]
    public async Task ControlCharacters_BecomeSpaces_InTheSentenceAndInTheError()
    {
        var capture = await SendAsync(409, """{"Errors":[{"Errors":["#/a:\r\nNumber\tExpected\u0007\u001b[31m"]}],"Message":"Not\ncompliant."}""");

        capture.Message.ShouldBe("Not compliant. #/a:  Number Expected  [31m");
        capture.Message!.ShouldAllBe(character => !char.IsControl(character));
    }

    // Nothing but the sentence and that one error: not the annotation and the view, not a hint, and nothing of an
    // exception that a platform in development may write into its answer.
    [Fact]
    public async Task NothingElseOfTheBody_IsKept()
    {
        var capture = await SendAsync(
            409,
            """{"Errors":[{"AnnotationKey":"usg.acme.hr","ViewName":"stage","Errors":["#/a: NumberExpected"]}],"Message":"Not compliant.","Hint":"Use force.","ErrorCode":"SchemaViolation","Details":{"connection":"AccountKey=anvil"},"Error":{"StackTrace":"at Cosmos.Write()"}}""");

        capture.Message.ShouldBe("Not compliant. #/a: NumberExpected");
        capture.Code.ShouldBe("SchemaViolation");
        capture.Version.ShouldBeNull();
    }

    // The SDK reads the answer after the handler, so the handler takes nothing from it.
    [Fact]
    public async Task TheAnswer_IsStillThereForTheSdk()
    {
        using var invoker = new HttpMessageInvoker(new WriteRecordingHandler("/api") { InnerHandler = new Answering(409, Refusal) });
        WriteCapture.Begin();

        try
        {
            using var response = await invoker.SendAsync(Patch(), TestContext.Current.CancellationToken);

            (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldBe(Refusal);
        }
        finally
        {
            WriteCapture.End();
        }
    }

    private static HttpRequestMessage Patch()
    {
        return new HttpRequestMessage(HttpMethod.Patch, "http://platform.example/api/v1/fourth-wall/toons-and-tyrants/stage/configuration/usg.acme.hr")
        {
            Content = new StringContent("""[{"op":"replace","path":"/hr/survivalTracking/livesPerEmployee","value":10}]""", Encoding.UTF8, "application/json-patch+json"),
        };
    }

    // One write through the handler, as the stage's writer sends one: what the handler kept of the answer.
    private static async Task<WriteCapture> SendAsync(int status, string body)
    {
        using var invoker = new HttpMessageInvoker(new WriteRecordingHandler("/api") { InnerHandler = new Answering(status, body) });
        var capture = WriteCapture.Begin();

        try
        {
            using var request = Patch();
            using var response = await invoker.SendAsync(request, TestContext.Current.CancellationToken);

            return capture;
        }
        finally
        {
            WriteCapture.End();
        }
    }

    // The platform, for one answer.
    private sealed class Answering(int status, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(new HttpResponseMessage((HttpStatusCode)status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            });
        }
    }
}
