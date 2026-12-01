using _42.Platform.Exhibition.Apps.Cad;
using _42.Platform.Exhibition.Apps.Shared;

// STORYTELLER_ENDPOINT, STORYTELLER_KEY (@{organization}.{project}.{view}.rst.cad) and the variables of the machine's
// credential come from the environment: from the Container App, or from the exhibition's Aspire host.
var builder = WebApplication.CreateBuilder(args);
builder.AddExhibitionApp(new CadApp());

var app = builder.Build();
app.UseExhibitionApp();
app.Run();

// WebApplicationFactory<Program> in the tests.
public partial class Program;
