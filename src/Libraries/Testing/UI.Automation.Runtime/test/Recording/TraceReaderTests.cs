using System.IO.Abstractions.TestingHelpers;
using _42.Testing.UI.Automation.Runtime.Recording;
using _42.Testing.UI.Automation.Runtime.UnitTests.Fakes;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Recording;

public sealed class TraceReaderTests
{
    [Fact]
    public void Parse_PairsEachCallWithItsEnd_InTheOrderTheyStarted()
    {
        var fixture = new TraceFixture(wallTime: 1796246425546, monotonicTime: 978.702);
        var group = fixture.Group("Step 1 · Open the form", 1008.5);
        fixture.Call("Frame", "goto", 3340.1, 3385.2, new { url = "/" }, parentId: group);
        fixture.Expect("internal:label=\"Keys\"i", "to.be.visible", 3709.9, 3725.8, group);
        fixture.EndGroup(group, 3728.6);
        fixture.Call("Page", "screencastStart", 996.1, 997.2);

        var log = TraceReader.Parse(fixture.Lines);

        log.WallTime.ShouldBe(1796246425546);
        log.MonotonicTime.ShouldBe(978.702);
        log.Calls.Select(call => call.Method).ShouldBe(["screencastStart", "tracingGroup", "goto", "expect"]);
        var expect = log.Calls[^1];
        expect.ParentId.ShouldBe(group);
        expect.Title.ShouldBe("Expect \"ToBeVisibleAsync\"");
        expect.Param("selector").ShouldBe("internal:label=\"Keys\"i");
        expect.EndTime.ShouldBe(3725.8);
        expect.Failed.ShouldBeFalse();
        log.Calls[1].EndTime.ShouldBe(3728.6);
        log.FirstCall("screencastStart").ShouldNotBeNull().EndTime.ShouldBe(997.2);
    }

    [Fact]
    public void Parse_KeepsTheMessageOfAFailedCall_AndACallThatDidNotEnd()
    {
        var fixture = new TraceFixture();
        fixture.Expect("internal:text=\"Missing\"i", "to.be.visible", 10, 1010, error: "Expect failed");
        fixture.Call("Frame", "click", 1020, null, new { selector = "internal:role=button" });

        var log = TraceReader.Parse(fixture.Lines.Append("{\"type\":\"after\",\"callId\":\"call@9\",\"endTime\":5,\"error\":{\"error\":{\"message\":\"old form\"}}}").Append("{\"type\":\"before\",\"callId\":\"call@9\",\"class\":\"Frame\",\"method\":\"click\",\"startTime\":3,\"params\":{}}"));

        log.Calls.Single(call => call.CallId == "call@1").Error.ShouldBe("Expect failed");
        log.Calls.Single(call => call.CallId == "call@2").EndTime.ShouldBeNull();
        log.Calls.Single(call => call.CallId == "call@9").Error.ShouldBe("old form");
    }

    [Fact]
    public void Parse_SkipsLinesThatAreNotJson_OrNotCalls()
    {
        var log = TraceReader.Parse([string.Empty, "not json", "{\"type\":\"frame-snapshot\"}", "{\"type\":\"before\"}", "[1,2]", "{\"type\":\"before\",\"callId\":\"call@1\",\"class\":\"Frame\",\"method\":\"click\",\"startTime\":1,\"params\":{}}"]);

        log.Calls.ShouldHaveSingleItem().Method.ShouldBe("click");
        log.WallTime.ShouldBeNull();
    }

    [Fact]
    public async Task ReadAsync_ReadsTheTraceEntriesOfTheZip_NotTheNetworkOrStacks()
    {
        var files = new MockFileSystem();
        var path = files.Path.Combine(files.Path.GetTempPath(), "trace.zip");
        var fixture = new TraceFixture();
        fixture.Call("Page", "screencastStart", 1, 2);
        fixture.WriteZip(files, path);

        var log = await TraceReader.ReadAsync(files, path, TestContext.Current.CancellationToken);

        log.Calls.ShouldHaveSingleItem().Method.ShouldBe("screencastStart");
    }
}
