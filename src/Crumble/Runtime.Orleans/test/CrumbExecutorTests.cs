using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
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
        var log = new ErrorLog();
        var failure = new InvalidOperationException("crumb");

        var context = await FailAsync(failure, new ServiceCollection().AddSingleton<ILoggerProvider>(log));

        log.Exceptions.ShouldBe([failure]);
        context.Exception.ShouldBeSameAs(failure);
    }

    [Fact]
    public async Task A_failure_that_the_tracer_cannot_log_is_known_when_the_crumb_ends()
    {
        var log = new ErrorLog();
        var failure = new InvalidOperationException("crumb");
        Exception? atTheEnd = null;
        var tracer = new Mock<ICrumbTracer>();
        tracer
            .Setup(static mock => mock.LogException(It.IsAny<Exception>(), It.IsAny<ICrumbInnerExecutionContext>()))
            .Throws(static () => new NotSupportedException("tracer"));
        tracer
            .Setup(static mock => mock.LogAfterMiddlewares(It.IsAny<ICrumbInnerExecutionContext>()))
            .Callback((ICrumbInnerExecutionContext context) => atTheEnd = context.Exception);

        await FailAsync(failure, new ServiceCollection().AddSingleton<ILoggerProvider>(log).AddScoped(_ => tracer.Object));

        atTheEnd.ShouldBeSameAs(failure);
        log.Exceptions.Count(exception => exception == failure).ShouldBe(1);
        log.Exceptions.ShouldContain(static exception => exception is NotSupportedException);
    }

    private static async Task<ICrumbInnerExecutionContext> FailAsync(Exception failure, IServiceCollection services)
    {
        await using var provider = services.AddLogging().AddCrumble().BuildServiceProvider();
        await using var executor = new CrumbExecutor(provider.CreateAsyncScope());
        var context = new CrumbInnerExecutionContext
        {
            CrumbKey = "key",
            ExecutionContext = new OrleansCrumbExecutionContext(),
            Settings = Mock.Of<ICrumbExecutionSetting>(),
        };

        await Should.ThrowAsync<Exception>(() => executor.ExecuteCrumbWithMiddlewares(context, () => Task.FromException(failure)));
        return context;
    }

    private sealed class ErrorLog : ILoggerProvider, ILogger
    {
        public List<Exception?> Exceptions { get; } = [];

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Error;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel))
            {
                Exceptions.Add(exception);
            }
        }

        public void Dispose()
        {
            // no operation
        }
    }
}
