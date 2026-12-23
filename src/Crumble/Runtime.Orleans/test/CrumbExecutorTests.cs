using Microsoft.Extensions.DependencyInjection;
using Moq;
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

    [Fact]
    public async Task A_failure_of_the_crumb_is_logged_once()
    {
        var failure = new InvalidOperationException("crumb");
        var run = new CrumbRun();

        await Should.ThrowAsync<InvalidOperationException>(() => run.ExecuteAsync(() => throw failure));

        run.Log.Exceptions.ShouldBe([failure]);
        run.Context.Exception.ShouldBeSameAs(failure);
    }

    [Fact]
    public async Task A_failure_that_the_tracer_cannot_log_is_known_when_the_crumb_ends()
    {
        var failure = new InvalidOperationException("crumb");
        Exception? atTheEnd = null;
        var tracer = new Mock<ICrumbTracer>();
        tracer
            .Setup(static mock => mock.LogException(It.IsAny<Exception>(), It.IsAny<ICrumbInnerExecutionContext>()))
            .Throws(static () => new NotSupportedException("tracer"));
        tracer
            .Setup(static mock => mock.LogAfterMiddlewaresAsync(It.IsAny<ICrumbInnerExecutionContext>()))
            .Callback((ICrumbInnerExecutionContext context) => atTheEnd = context.Exception)
            .Returns(Task.CompletedTask);
        var run = new CrumbRun().WithTracer(_ => tracer.Object);

        await Should.ThrowAsync<NotSupportedException>(() => run.ExecuteAsync(() => throw failure));

        atTheEnd.ShouldBeSameAs(failure);
        run.Log.Exceptions.Count(exception => exception == failure).ShouldBe(1);
        run.Log.Exceptions.ShouldContain(static exception => exception is NotSupportedException);
    }
}
