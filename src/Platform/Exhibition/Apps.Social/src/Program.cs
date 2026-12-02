using _42.Platform.Exhibition.Apps.Shared;
using _42.Platform.Exhibition.Apps.Social;

// STORYTELLER_ENDPOINT, STORYTELLER_KEY (@{organization}.{project}.{view}.rst.social) and the variables of the
// machine's credential come from the environment: from the Container App, or from the exhibition's Aspire host.
var builder = WebApplication.CreateBuilder(args);
builder.AddExhibitionApp(new SocialApp());

var app = builder.Build();
app.UseExhibitionApp();
app.Run();

// WebApplicationFactory<Program> in the tests.
public partial class Program;
