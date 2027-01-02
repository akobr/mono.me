using System.Diagnostics;
using System.Text.Json;
using Shouldly;
using Xunit;

namespace _42.Crumble.Runtime.TickerQ.UnitTests;

/// <summary>The request of a job brings the context of the caller.</summary>
public class CrumbJobRequestTests
{
    private static readonly Guid HostId = Guid.NewGuid();

    [Fact]
    public void Properties_arrive_with_their_type()
    {
        var properties = new Dictionary<string, object>
        {
            ["string"] = "a",
            ["bool"] = true,
            ["char"] = 'a',
            ["byte"] = (byte)1,
            ["short"] = (short)-1,
            ["int"] = 1,
            ["long"] = long.MaxValue,
            ["ulong"] = ulong.MaxValue,
            ["float"] = 0.1f,
            ["double"] = double.PositiveInfinity,
            ["decimal"] = 1.10m,
            ["Guid"] = Guid.CreateVersion7(),
            ["DateTime"] = new DateTime(2027, 1, 4, 5, 0, 0, DateTimeKind.Utc).AddTicks(1),
            ["DateTimeOffset"] = new DateTimeOffset(2027, 1, 4, 5, 0, 0, TimeSpan.FromHours(2)),
            ["DateOnly"] = new DateOnly(2027, 1, 4),
            ["TimeOnly"] = new TimeOnly(5, 1),
            ["TimeSpan"] = TimeSpan.FromMinutes(-1),
        };

        var read = CrumbJobRequest.FromBytes(CreateRequest(properties).ToBytes());

        read.HostId.ShouldBe(HostId);
        read.ContextKey.ShouldBe("tenant-a");
        read.Flags.ShouldBe(["Flag"]);
        read.Properties.ShouldBe(properties, ignoreOrder: true);
        ((DateTime)read.Properties["DateTime"]).Kind.ShouldBe(DateTimeKind.Utc);
        ((DateTimeOffset)read.Properties["DateTimeOffset"]).Offset.ShouldBe(TimeSpan.FromHours(2));
    }

    [Fact]
    public void A_property_of_another_type_fails()
    {
        var request = CreateRequest(new Dictionary<string, object> { ["order"] = new Order("A-1", 4) });

        Should.Throw<NotSupportedException>(request.ToBytes).Message.ShouldContain(nameof(Order));
    }

    /// <summary>The options of the application have the limit for an input.</summary>
    [Fact]
    public void An_input_can_have_many_levels()
    {
        var input = JsonElement.Parse(new string('[', 900) + new string(']', 900), new JsonDocumentOptions { MaxDepth = 900 });

        var read = CrumbJobRequest.FromBytes((CreateRequest([]) with { Input = input }).ToBytes());

        read.Input.ShouldNotBeNull().GetRawText().ShouldBe(input.GetRawText());
    }

    [Fact]
    public void The_trace_of_the_caller_is_a_remote_one()
    {
        using var activity = new Activity("caller").SetIdFormat(ActivityIdFormat.W3C).Start();
        var request = CreateRequest([]) with { TraceParent = activity.Id, TraceState = "a=b" };

        var trace = CrumbJobRequest.FromBytes(request.ToBytes()).Trace;

        trace.TraceId.ShouldBe(activity.TraceId);
        trace.SpanId.ShouldBe(activity.SpanId);
        trace.TraceState.ShouldBe("a=b");
        trace.IsRemote.ShouldBeTrue();
        CreateRequest([]).Trace.ShouldBe(default);
    }

    private static CrumbJobRequest CreateRequest(Dictionary<string, object> properties) => new()
    {
        HostId = HostId,
        ContextKey = "tenant-a",
        Flags = ["Flag"],
        Properties = properties,
    };
}
