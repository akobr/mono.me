using Microsoft.Extensions.Configuration;

namespace _42.Testing.UI.Automation;

// Creates the reviewer of a recording run (Recording:Review:Enabled) from its section Recording:Review:<Name>. Throws
// with a message that names the missing or wrong setting, e.g. the API key.
public interface IRecordingReviewerProvider
{
    string Name { get; }

    IRecordingReviewer CreateReviewer(IServiceProvider services, IConfiguration section);
}
