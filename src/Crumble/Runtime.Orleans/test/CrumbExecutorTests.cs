using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

namespace _42.Crumble.Runtime.Orleans.UnitTests;

public class CrumbExecutorTests
{
    [Fact]
    public async Task A_crumb_cannot_be_created_before_its_context_is_prepared()
    {
        await using var executor = new CrumbExecutor(new ServiceCollection().BuildServiceProvider().CreateAsyncScope());

        var exception = Should.Throw<InvalidOperationException>(() => executor.CreateCrumbInstance<object>());

        exception.Message.ShouldContain(nameof(CrumbExecutor.PrepareExecutionContext));
    }
}
