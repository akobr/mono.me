using Shouldly;
using Xunit;

namespace _42.Crumble.SourceGenerator.Shared.UnitTests;

/// <summary>What a call between crumbs keeps on each host.</summary>
public sealed class CallTests : IAsyncDisposable
{
    private readonly Application _application = new();

    public ValueTask DisposeAsync() => _application.DisposeAsync();

    [Fact]
    public async Task A_called_crumb_gets_the_key_of_its_caller_and_a_copy_of_its_flags_and_properties()
    {
        var context = CreateContext();
        ContextReport[] reports;

        using (RunningCrumbContext.Enter(context))
        {
            reports = await _application.Get<IContextCrumbsExecutor>().CallInEachWay();
        }

        reports.Length.ShouldBe(4);

        // the three called crumbs, and the caller after what they changed
        foreach (var report in reports)
        {
            report.ContextKey.ShouldBe("tenant-a");
            report.Flags.ShouldBe(["added by the caller", "given"]);
            report.Properties.ShouldBe(new Dictionary<string, object> { ["number"] = 2, ["text"] = "b" }, ignoreOrder: true);
        }

        reports.Select(static report => report.Id).Append(context.Id).ShouldBeUnique();
        context.Flags.ShouldBe(["given"]);
        context.Properties["number"].ShouldBe(1);
    }

    [Fact]
    public async Task A_started_crumb_gets_the_context_as_it_was_at_the_start()
    {
        string executionId;

        using (RunningCrumbContext.Enter(CreateContext()))
        {
            executionId = await _application.Flow.ExecuteCrumbAsync<string>(CrumbKeys.ContextCrumbs.StartAndChange);
        }

        var report = await _application.Checkpoint.NextReport();
        report.Id.ToString("D").ShouldBe(executionId);
        report.ContextKey.ShouldBe("tenant-a");
        report.Flags.ShouldBe(["given"]);
        report.Properties["number"].ShouldBe(1);
    }

    [Fact]
    public async Task An_executor_uses_the_key_of_its_own_context_provider()
    {
        var executor = new ContextCrumbsExecutor(
            _application.Get<InProcess.InProcessCrumbRunner>(),
            CrumbExecutionContextProvider.FromContextKey("tenant-b"));

        (await executor.CallInEachWay()).ShouldAllBe(static report => report.ContextKey == "tenant-b");
    }

    [Fact]
    public async Task Each_form_of_a_crumb_runs()
    {
        var crumbs = _application.Get<IOrderCrumbsExecutor>();

        (await crumbs.Describe(new Order("A-1", 4))).ShouldBe("Order { Number = A-1, Quantity = 4 }");
        (await crumbs.Count()).ShouldBe(1);
        await crumbs.Forget();
        (await crumbs.Count()).ShouldBe(0);
        (await Should.ThrowAsync<InvalidOperationException>(() => crumbs.Fail("no stock"))).Message.ShouldBe("no stock");
    }

    [Fact]
    public async Task An_input_can_be_of_a_derived_type_and_an_output_can_be_dropped()
    {
        var order = new UrgentOrder("A-1", 4, "late");

        (await _application.Flow.ExecuteCrumbAsync<UrgentOrder, string>(CrumbKeys.OrderCrumbs.Describe, order)).ShouldContain("Reason = late");
        await _application.Flow.ExecuteCrumbAsync(CrumbKeys.OrderCrumbs.Describe, order);

        _application.Get<OrderLog>().Orders.ShouldBe([order, order]);
    }

    private static CrumbExecutionContext CreateContext()
    {
        var context = new CrumbExecutionContext { ContextKey = "tenant-a" };
        context.Flags.Add("given");
        context.Properties["number"] = 1;
        context.Properties["text"] = "b";
        return context;
    }
}
