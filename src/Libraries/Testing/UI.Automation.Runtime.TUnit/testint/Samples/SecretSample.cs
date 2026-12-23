using _42.Testing.UI.Automation.Runtime.Users;
using TUnit.Core;
using TUnit.Core.Executors;

namespace _42.Testing.UI.Automation.Runtime.TUnit.IntegrationTests.Samples;

// Tests that register a made-up secret and then end with it in the text of their exception, each in another way.
[Explicit]
public sealed class SecretSample : AutomationTest
{
    // The secret every sample registers.
    public const string Secret = "sample-key.0123456789abcdef";

    // As long as the key of a machine, so an assertion on a text with it shows only a part.
    public const string LongSecret = "sample.YWNtZTpiaWxsaW5nOmNpLW1hY2hpbmU.Q7x9Lm2Vn4Rt8Zp1_-Kd3Fh6Ty5Bw0Cq8Js7Gx4Nv2M";

    [Before(HookType.Test)]
    public void RegisterTheSecret()
    {
        Scope.AddSecret(Secret);
        Scope.AddSecret(LongSecret);
    }

    [Test]
    public void FromTheBody()
    {
        throw new InvalidOperationException($"The page shows {Secret}.");
    }

    [Test]
    public void FromAnInnerException()
    {
        try
        {
            throw new ArgumentException($"The dialog holds {Secret}.");
        }
        catch (ArgumentException exception)
        {
            throw new InvalidOperationException("The dialog did not close.", exception);
        }
    }

    // As a wait of Playwright ends, and a helper that adds what it saw.
    [Test]
    public void AsATimeout()
    {
        throw new TimeoutException($"The page did not copy {Secret}.", new TimeoutException("Timeout 100ms exceeded."));
    }

    [Test]
    public void AsACancellation()
    {
        throw new OperationCanceledException($"The request of {Secret} was cancelled.");
    }

    [Test]
    public async Task AsAnAssertion()
    {
        await Assert.That($"Authorization: ApiKey {Secret}").IsEqualTo("Authorization: none");
    }

    // TUnit shows about 50 characters of each text around the first difference, so not the whole secret.
    [Test]
    public async Task AsACutComparison()
    {
        var header = $"Authorization: ApiKey {LongSecret}";
        await Assert.That(header).IsEqualTo(header[..^10] + "0123456789, and more text after it");
    }

    [Test]
    public void AsABlockingFailure()
    {
        throw new UserLeaseException($"No user signs in with {Secret}.");
    }

    // Never run again (RetryPolicy).
    [Test]
    public void AsADataConflict()
    {
        throw new DataConflictException($"The key {Secret} exists already.");
    }

    // Fails once, then passes: the reports keep the first attempt.
    [Test]
    public void AtTheFirstAttempt()
    {
        if (TestContext.Current?.Execution.CurrentRetryAttempt == 0)
        {
            throw new InvalidOperationException($"The first attempt saw {Secret}.");
        }
    }

    [Test]
    [TestExecutor<OwnExecutor>]
    public void WithAnExecutorOfItsOwn()
    {
        throw new InvalidOperationException($"{OwnExecutor.Value.Value}: {Secret}.");
    }

    // Its rule reads the type of the exception.
    [Test]
    [RetryOnFormatException]
    public void WithARetryRuleOfItsOwn()
    {
        throw new FormatException($"The row of {Secret} has no date.");
    }

    // The body answers the end of its time with an exception, which TUnit adds to its own.
    [Test]
    [Timeout(300)]
    public async Task AfterItsTime(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }
        catch (OperationCanceledException exception)
        {
            throw new InvalidOperationException($"The time was over with {Secret} on the page.", exception);
        }
    }

    [Test]
    public void AsASkip()
    {
        Skip.Test($"No machine has {Secret}.");
    }
}
