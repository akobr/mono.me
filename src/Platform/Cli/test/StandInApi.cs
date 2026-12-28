using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Text;
using System.Threading.Tasks;

namespace _42.Platform.Cli.UnitTests;

// A Storyteller API on this machine that answers the given paths, and 404 to the others, for a real sform process.
public sealed class StandInApi : IDisposable
{
    private readonly HttpListener _listener;
    private readonly ConcurrentDictionary<string, Answer> _answers = new(StringComparer.Ordinal);
    private readonly TaskCompletionSource _asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Task _server;
    private string? _held;

    public StandInApi()
    {
        (_listener, BaseUrl) = Listen();
        _server = ServeAsync();
    }

    public string BaseUrl { get; }

    // The paths of the requests, below the base URL.
    public ConcurrentQueue<string> Requests { get; } = new();

    // path: below the base URL, such as v1/org1/proj1/default/configuration/exe.a.b.c/resolved.
    public void Reply(string path, int status, string body, string? secretsWithheld = null)
    {
        _answers[path] = new Answer(status, body, secretsWithheld);
    }

    // Keeps the answer of the path back until Release; the task ends once the path is asked for.
    public Task Hold(string path)
    {
        _held = path;
        return _asked.Task;
    }

    public void Release()
    {
        _released.TrySetResult();
    }

    public void Dispose()
    {
        Release();

        // Not Stop first: on Linux a Close after it listens on the port once more, which a parallel test may have by then.
        _listener.Close();
        _server.GetAwaiter().GetResult();
    }

    // A parallel test may take the free port before this one listens on it.
    private static (HttpListener Listener, string BaseUrl) Listen()
    {
        for (var attempt = 1; ; attempt++)
        {
            var baseUrl = $"http://localhost:{SformProcess.ClosedPort()}/api";
            var listener = new HttpListener();
            listener.Prefixes.Add($"{baseUrl}/");

            try
            {
                listener.Start();
                return (listener, baseUrl);
            }
            catch (HttpListenerException) when (attempt < 5)
            {
                // Another port. A listener that did not start holds nothing.
            }
        }
    }

    private async Task ServeAsync()
    {
        while (true)
        {
            HttpListenerContext context;

            try
            {
                context = await _listener.GetContextAsync();
            }
            catch (Exception exception) when (exception is HttpListenerException or ObjectDisposedException or InvalidOperationException)
            {
                return;
            }

            var path = context.Request.Url!.AbsolutePath["/api/".Length..];
            Requests.Enqueue(path);

            if (path == _held)
            {
                _asked.TrySetResult();
                await _released.Task;
            }

            var answer = _answers.GetValueOrDefault(path) ?? new Answer(404, """{"Message":"Not found.","ErrorCode":"NotFound"}""", null);

            try
            {
                context.Response.StatusCode = answer.Status;
                context.Response.ContentType = "application/json";

                if (answer.SecretsWithheld is not null)
                {
                    context.Response.Headers["X-2S-Secrets-Withheld"] = answer.SecretsWithheld;
                }

                context.Response.Close(Encoding.UTF8.GetBytes(answer.Body), willBlock: true);
            }
            catch (Exception exception) when (path == _held && exception is HttpListenerException or ObjectDisposedException)
            {
                // The process that asked has ended, or this API.
            }
        }
    }

    private sealed record Answer(int Status, string Body, string? SecretsWithheld);
}
