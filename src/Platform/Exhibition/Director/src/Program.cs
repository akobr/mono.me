using _42.Platform.Exhibition.Director.Hosting;
using _42.Platform.Exhibition.Shared;

var builder = WebApplication.CreateBuilder(args);
builder.AddExhibitionService(options =>
{
    options.ServiceName = DirectorHostExtensions.ServiceName;

    // The two POST routes take a visitor's token from the SPA.
    options.AllowAuthorizationHeader = true;
});
builder.AddDirector();

var app = builder.Build();
app.UseExhibitionService();
app.MapDirector();
app.Run();

// WebApplicationFactory<Program> in the tests.
public partial class Program;
