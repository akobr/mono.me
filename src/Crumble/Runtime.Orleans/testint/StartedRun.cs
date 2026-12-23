namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

/// <summary>What a started crumb saw.</summary>
/// <param name="ContextKey">The context key it ran under.</param>
/// <param name="Flags">The flags of its context.</param>
/// <param name="Properties">The properties of its context, each as <c>name=value</c>.</param>
/// <param name="Input">Its input, if it takes one.</param>
public sealed record StartedRun(string ContextKey, string[] Flags, string[] Properties, string? Input);
