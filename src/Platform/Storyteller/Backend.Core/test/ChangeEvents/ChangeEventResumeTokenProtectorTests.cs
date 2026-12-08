using System.Buffers.Text;
using System.Text;
using _42.Platform.Storyteller.ChangeEvents;

namespace _42.Platform.Storyteller.Backend.Core.UnitTests.ChangeEvents;

// The sealed resume tokens of the watch (spec 424-49, section 7): a client cannot read the sequence of a token, tell two
// tokens of one position apart from tokens of two positions, or make a token by hand; every instance of a deployment
// reads the tokens of the others, as they share the key of the store.
public class ChangeEventResumeTokenProtectorTests
{
    private static readonly ChangeEventResumeToken Token = ChangeEventResumeToken.Create("northwind", "crm", "default", 42);

    private readonly InMemoryChangeEventTokenKeyStore _store = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("northwind", "crm", "default", 0L)]
    [InlineData("acme-corp", "web.app", "feature_1", long.MaxValue)]
    [InlineData("a|b", "c%d", "e f", 7L)]
    public async Task Protect_UnprotectsToTheSameToken(string organization, string project, string view, long sequence)
    {
        var protector = new ChangeEventResumeTokenProtector(_store);
        var token = ChangeEventResumeToken.Create(organization, project, view, sequence);

        var sealedToken = await protector.ProtectAsync(token, Cancellation);

        (await protector.TryUnprotectAsync(sealedToken, Cancellation)).ShouldBe(token);
        sealedToken.Length.ShouldBeLessThanOrEqualTo(ChangeEventResumeTokenProtector.MaxLength);
    }

    [Fact]
    public async Task TheTokens_ShowNothingOfTheirPosition()
    {
        var protector = new ChangeEventResumeTokenProtector(_store);

        var first = await protector.ProtectAsync(Token, Cancellation);
        var again = await protector.ProtectAsync(Token, Cancellation);
        var moved = await protector.ProtectAsync(Token.At(1_234_567_890), Cancellation);

        again.ShouldNotBe(first, "two tokens of one position differ");
        new[] { first.Length, again.Length, moved.Length }.Distinct().ShouldHaveSingleItem("the length does not count the digits of the sequence");

        foreach (var token in new[] { first, again, moved })
        {
            Encoding.Latin1.GetString(Base64Url.DecodeFromChars(token)).ShouldNotContain("northwind");
            token.ShouldNotContain(Token.Format()[..10]);
        }
    }

    [Fact]
    public async Task APlainToken_AChangedToken_OrGarbage_DoNotUnprotect()
    {
        var protector = new ChangeEventResumeTokenProtector(_store);
        var sealedToken = await protector.ProtectAsync(Token, Cancellation);
        var bytes = Base64Url.DecodeFromChars(sealedToken);
        bytes[^1] ^= 0x01;

        (await protector.TryUnprotectAsync(Token.Format(), Cancellation)).ShouldBeNull("a plain token cannot be made by hand");
        (await protector.TryUnprotectAsync(Base64Url.EncodeToString(bytes), Cancellation)).ShouldBeNull();
        (await protector.TryUnprotectAsync(sealedToken[..^4], Cancellation)).ShouldBeNull();
        (await protector.TryUnprotectAsync("nonsense", Cancellation)).ShouldBeNull();
        (await protector.TryUnprotectAsync("not base64url!", Cancellation)).ShouldBeNull();
        (await protector.TryUnprotectAsync(string.Empty, Cancellation)).ShouldBeNull();
        (await protector.TryUnprotectAsync(null, Cancellation)).ShouldBeNull();
        (await protector.TryUnprotectAsync(new string('A', ChangeEventResumeTokenProtector.MaxLength + 4), Cancellation)).ShouldBeNull();
    }

    [Fact]
    public async Task TheInstancesOfADeployment_ShareTheKeyOfTheStore()
    {
        var issuing = new ChangeEventResumeTokenProtector(_store);
        var reading = new ChangeEventResumeTokenProtector(_store);
        var otherDeployment = new ChangeEventResumeTokenProtector(new InMemoryChangeEventTokenKeyStore());

        var sealedToken = await issuing.ProtectAsync(Token, Cancellation);

        (await reading.TryUnprotectAsync(sealedToken, Cancellation)).ShouldBe(Token);
        (await otherDeployment.TryUnprotectAsync(sealedToken, Cancellation)).ShouldBeNull("a token of another key does not unprotect");
        (await _store.GetAsync(Cancellation)).ShouldNotBeNull().Length.ShouldBe(ChangeEventResumeTokenProtector.KeySize);
    }

    // Two instances create a key at once: the one that stores second uses the first one's.
    [Fact]
    public async Task AKeyStoredByAnotherInstanceFirst_IsTheOneUsed()
    {
        var store = new RacingStore();
        var protector = new ChangeEventResumeTokenProtector(store);

        var sealedToken = await protector.ProtectAsync(Token, Cancellation);

        store.Creates.ShouldBe(1);
        (await new ChangeEventResumeTokenProtector(store.Winner).TryUnprotectAsync(sealedToken, Cancellation)).ShouldBe(Token);
    }

    // Answers no key at the first read, refuses the create because another instance stored its key meanwhile.
    private sealed class RacingStore : IChangeEventTokenKeyStore
    {
        private int _reads;

        public InMemoryChangeEventTokenKeyStore Winner { get; } = new();

        public int Creates { get; private set; }

        public async Task<byte[]?> GetAsync(CancellationToken cancellationToken = default)
        {
            return Interlocked.Increment(ref _reads) == 1 ? null : await Winner.GetAsync(cancellationToken);
        }

        public async Task<bool> TryCreateAsync(byte[] key, CancellationToken cancellationToken = default)
        {
            Creates++;
            await Winner.TryCreateAsync(Enumerable.Range(0, ChangeEventResumeTokenProtector.KeySize).Select(index => (byte)index).ToArray(), cancellationToken);
            return false;
        }
    }
}
