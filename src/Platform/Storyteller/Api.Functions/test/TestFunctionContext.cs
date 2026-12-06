using Microsoft.Azure.Functions.Worker;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

internal sealed class TestFunctionContext : FunctionContext
{
    public TestFunctionContext(IServiceProvider services)
    {
        Items = new Dictionary<object, object>();
        Features = new TestInvocationFeatures();
        InstanceServices = services;
    }

    public override string InvocationId => Invocation;

    public string Invocation { get; set; } = "invocation";

    public override string FunctionId { get; } = "function";

    public override TraceContext TraceContext => throw new NotSupportedException();

    // The binding data of the invocation (the route values of an HTTP trigger); a test without it does not bind.
    public override BindingContext BindingContext => BindingData is { } data ? new TestBindingContext(data) : throw new NotSupportedException();

    public IReadOnlyDictionary<string, object?>? BindingData { get; set; }

    public override RetryContext RetryContext => throw new NotSupportedException();

    public override IServiceProvider InstanceServices { get; set; }

    public override FunctionDefinition FunctionDefinition => Definition ?? throw new NotSupportedException();

    public FunctionDefinition? Definition { get; set; }

    public override IDictionary<object, object> Items { get; set; }

    public override IInvocationFeatures Features { get; }

    public override CancellationToken CancellationToken => Token;

    public CancellationToken Token { get; set; }
}

internal sealed class TestBindingContext(IReadOnlyDictionary<string, object?> data) : BindingContext
{
    public override IReadOnlyDictionary<string, object?> BindingData => data;
}
