using System.Globalization;
using _42.Platform.UI.Admin.AutomationTests.Narration;
using _42.Testing.UI.Automation.Runtime.Settings;
using _42.Testing.UI.Automation.Runtime.TUnit;

namespace _42.Platform.UI.Admin.AutomationTests.Checks;

// The patterns of the recording profile (Output:Normalize of the committed testsettings.recording.json) over lines of the
// suite's own snapshots: a value that changes in every run (a time, a date, a random id) reads the same in two
// recordings of one commit, so that the output diff shows what a change did and nothing else, and what is beside the
// value still shows. Plain TUnit tests, no target. A pattern without a line here fails.
[Category(PlatformCategories.Checks)]
[Unreported]
public sealed class RecordingPatternsTests
{
    // Each value that changes, as two runs show it.
    private static readonly IReadOnlyList<Sample> Samples =
    [
        // The dates in the five formats of the settings, with the time of day and the browser's zone in winter and summer.
        new(
            "- definition: 2026-12-23 16:14 GMT+1",
            "- definition: 2027-07-02 09:06 GMT+2",
            "- definition: <date> <time> <zone>",
            "- definition: 2026-12-23 16:14 UTC",
            "- definition: 2026-12-23 16:14 GMT+3",
            "- definition: 2026-12-23 16:14 GMT+10",
            "- definition: 2026-12-23 16:14",
            "- definition: 2026-12-23",
            "- definition: 23.12.2026 16:14 GMT+1",
            "- definition: –"),
        new(
            "- text: \", 23.12.2026 16:00 GMT+1\"",
            "- text: \", 02.07.2027 09:06 GMT+2\"",
            "- text: \", <date dd.mm.yyyy> <time> <zone>\"",
            "- text: \", 12/23/2026 16:00 GMT+1\"",
            "- text: \", 23.12.2026\"",
            "- text: \"3 versions, 23.12.2026 16:00 GMT+1\""),
        new(
            "- definition: 12/23/2026 16:00 GMT+1",
            "- definition: 07/02/2027 09:06 GMT+2",
            "- definition: <date nn/nn/yyyy> <time> <zone>",
            "- definition: 2026-12-23 16:00 GMT+1",
            "- definition: 12/23/2026"),
        new(
            "- paragraph: Accepted 13 Nov 2026 16:00 GMT+1 when you created your organization",
            "- paragraph: Accepted 2 Jul 2027 09:06 GMT+2 when you created your organization",
            "- paragraph: Accepted <date d mmm yyyy> <time> <zone> when you created your organization",
            "- paragraph: Accepted 13 Nov 2026 16:00 GMT+1 when you signed in",
            "- paragraph: Accepted 2026-11-13 16:00 GMT+1 when you created your organization"),
        .. Enumerable.Range(1, 12).Select(CultureInfo.InvariantCulture.DateTimeFormat.GetAbbreviatedMonthName).Select(month => new Sample(
            $"- definition: 5 {month} 2026",
            $"- definition: 28 {month} 2027",
            "- definition: <date d mmm yyyy>",
            $"- definition: {month} 2026")),
        new(
            "- row \"2026-12-23 16:13 GMT+1 Reveal default <kv-1> v1 Standard Ada Lovelace User 1 7b903731… Copy to clipboard\":",
            "- row \"2026-12-24 08:59 GMT+1 Reveal default <kv-1> v1 Standard Ada Lovelace User 1 21d5afc1… Copy to clipboard\":",
            "- row \"<date> <time> <zone> Reveal default <kv-1> v1 Standard Ada Lovelace User 1 <id>… Copy to clipboard\":",
            "- row \"2026-12-23 16:13 GMT+1 Create default <kv-1> v1 Standard Ada Lovelace User 1 7b903731… Copy to clipboard\":",
            "- row \"2026-12-23 16:13 GMT+1 Reveal default <kv-1> v2 Standard Ada Lovelace User 1 7b903731… Copy to clipboard\":",
            "- row \"2026-12-23 16:13 GMT+1 Reveal default <kv-1> v1 Standard Grace Hopper User 1 7b903731… Copy to clipboard\":",
            "- row \"2026-12-23 16:13 GMT+1 Reveal default <kv-1> v1 Standard Ada Lovelace User 2 7b903731… Copy to clipboard\":",
            "- row \"2026-12-23 16:13 GMT+1 Reveal default <kv-1> v1 Standard Ada Lovelace User 1 00000000… Copy to clipboard\":"),

        // The time of the API's own texts, in UTC with its seconds.
        new(
            "- alert: The project 'acme.billing' was deleted on 2026-12-29 18:08:15Z; it is restorable until 2027-03-29 18:08:15Z.",
            "- alert: The project 'acme.billing' was deleted on 2027-01-04 09:30:02Z; it is restorable until 2027-04-04 09:30:02Z.",
            "- alert: The project 'acme.billing' was deleted on <date> <time hh:mm:ss>Z; it is restorable until <date> <time hh:mm:ss>Z.",
            "- alert: The project 'acme.billing' was deleted on 2026-12-29 18:08Z; it is restorable until 2027-03-29 18:08Z.",
            "- alert: The project 'acme.billing' was deleted on 2026-12-29 18:08:15; it is restorable until 2027-03-29 18:08:15.",
            "- alert: The project 'acme.billing' was deleted on 2026-12-29; it is restorable until 2027-03-29.",
            "- alert: The project 'acme.shipping' was deleted on 2026-12-29 18:08:15Z; it is restorable until 2027-03-29 18:08:15Z."),

        // The time in the name of an archive.
        new(
            "- text: \"Checked: nothing was written export-acme-billing-default-20261223-150359Z.zip: 499 unchanged.\"",
            "- text: \"Checked: nothing was written export-acme-billing-default-20261224-075907Z.zip: 499 unchanged.\"",
            "- text: \"Checked: nothing was written export-acme-billing-default-<time>.zip: 499 unchanged.\"",
            "- text: \"Checked: nothing was written export-acme-billing-default-20261223-150359Z.zip: 498 unchanged.\"",
            "- text: \"Checked: nothing was written export-acme-billing-default-git-20261223-150359Z.zip: 499 unchanged.\""),

        // The times ago at an edge.
        new(
            "- time: just now",
            "- time: 9 minutes ago",
            "- time: just now",
            "- time: 10 minutes ago"),
        new(
            "- row \"mach-589840 Annotation.Read any API key – just now Reset Delete mach-589840\":",
            "- row \"mach-f3b489 Annotation.Read any API key – 1 minute ago Reset Delete mach-f3b489\":",
            "- row \"<machine-id> Annotation.Read any API key – just now Reset Delete <machine-id>\":",
            "- row \"mach-589840 Annotation.Read any API key – 1 hour ago Reset Delete mach-589840\":",
            "- row \"mach-589840 Annotation.Read any API key – 12 minutes ago Reset Delete mach-589840\":",
            "- row \"mach-589840 Annotation.Read any API key – never Reset Delete mach-589840\":"),
        new(
            "- link \"Unit of execution v3 Ada Lovelace yesterday 0 configurations\":",
            "- link \"Unit of execution v3 Ada Lovelace 23 hours ago 0 configurations\":",
            "- link \"Unit of execution v3 Ada Lovelace yesterday 0 configurations\":",
            "- link \"Unit of execution v3 Ada Lovelace 22 hours ago 0 configurations\":",
            "- link \"Unit of execution v3 Ada Lovelace 23 hours ago 1 configuration\":",
            "- link \"Unit of execution v4 Ada Lovelace 23 hours ago 0 configurations\":"),
        new(
            "- row \"katherine@example.com Reader Pending Ada Lovelace in 4 days Copy link Resend Revoke\":",
            "- row \"katherine@example.com Reader Pending Ada Lovelace in 5 days Copy link Resend Revoke\":",
            "- row \"katherine@example.com Reader Pending Ada Lovelace in 4 days Copy link Resend Revoke\":",
            "- row \"katherine@example.com Reader Pending Ada Lovelace in 3 days Copy link Resend Revoke\":",
            "- row \"katherine@example.com Contributor Pending Ada Lovelace in 5 days Copy link Resend Revoke\":",
            "- row \"katherine@example.com Reader Revoked Ada Lovelace in 5 days Copy link Resend Revoke\":"),
        new(
            "- row \"<email-1> Reader Pending Ada Lovelace next week Copy link Resend Revoke\":",
            "- row \"<email-1> Reader Pending Ada Lovelace in 6 days Copy link Resend Revoke\":",
            "- row \"<email-1> Reader Pending Ada Lovelace next week Copy link Resend Revoke\":",
            "- row \"<email-1> Reader Pending Ada Lovelace in 2 weeks Copy link Resend Revoke\":",
            "- row \"<email-1> Reader Pending Ada Lovelace in 16 days Copy link Resend Revoke\":"),
        new(
            "- time: in 7 hours",
            "- time: in 8 hours",
            "- time: in 7 hours",
            "- time: in 6 hours",
            "- time: in 9 hours",
            "- time: in 18 hours"),
        new(
            "- time: in 23 hours",
            "- time: tomorrow",
            "- time: in 23 hours",
            "- time: in 22 hours",
            "- time: in 2 days",
            "- time: yesterday"),
        new(
            "- paragraph: Your conversation with the app must show the same code. The request ends in 15 minutes.",
            "- paragraph: Your conversation with the app must show the same code. The request ends in 14 minutes.",
            "- paragraph: Your conversation with the app must show the same code. The request ends in 14 minutes.",
            "- paragraph: Your conversation with the app must show the same code. The request ends in 13 minutes.",
            "- paragraph: Your conversation with the app must show the same code. The request ends within a minute.",
            "- paragraph: Your conversation with the app must show the same code."),

        // The random ids of what a test makes in the mock.
        new(
            "/<organization>/<project>/machines/mach-589840",
            "/<organization>/<project>/machines/mach-f3b489",
            "/<organization>/<project>/machines/<machine-id>",
            "/<organization>/<project>/machines/mach-billing-sync",
            "/<organization>/<project>/machines"),
        new(
            "- text: mach-50fe8",
            "- text: mach-636bf",
            "- text: <cut-machine-id>",
            "- text: mach-50fe80",
            "- text: mach-50fe"),
        new(
            "- definition: obj_7F528C44",
            "- definition: obj_A05229B9",
            "- definition: <object-id>",
            "- definition: obj_01",
            "- definition: –"),
        new(
            "\\\"Deletion\\\": { \\\"DeletionId\\\": \\\"del_my09upaq9wys\\\", \\\"RootKey\\\": \\\"sbt.<part-1>\\\"",
            "\\\"Deletion\\\": { \\\"DeletionId\\\": \\\"del_my0afjfnhuu5\\\", \\\"RootKey\\\": \\\"sbt.<part-1>\\\"",
            "\\\"Deletion\\\": { \\\"DeletionId\\\": \\\"<deletion-id>\\\", \\\"RootKey\\\": \\\"sbt.<part-1>\\\"",
            "\\\"Deletion\\\": { \\\"DeletionId\\\": \\\"del_my09upaq9wys\\\", \\\"RootKey\\\": \\\"rst.<part-1>\\\"",
            "\\\"Deletion\\\": { \\\"DeletionId\\\": \\\"\\\", \\\"RootKey\\\": \\\"sbt.<part-1>\\\""),

        // The thumbprint of a certificate that a test issued: whole, cut in the two lists, and what the revocation asks
        // for, which YAML quotes when it has digits only.
        new(
            "- code: 8CA19147D4F12D0C390798D3731675903E1EAC0B",
            "- code: 8067B2D18B1F6341FC33253923C740FE3887D849",
            "- code: <thumbprint>",
            "- code: A1B2C3D4E5F60718293A4B5C6D7E8F9012345678",
            "- code: 8CA19147D4F12D0C",
            "- text: 8CA19147D4F12D0C390798D3731675903E1EAC0B"),
        new(
            "- row \"mach-589840 Annotation.Read Configuration.Read any Certificate A098F6D8C840… 364 d just now Delete mach-589840\":",
            "- row \"mach-f3b489 Annotation.Read Configuration.Read any Certificate 1854206CB33F… 364 d just now Delete mach-f3b489\":",
            "- row \"<machine-id> Annotation.Read Configuration.Read any Certificate <thumbprint-12>… 364 d just now Delete <machine-id>\":",
            "- row \"mach-589840 Annotation.Read Configuration.Read any Certificate A098F6D8C8407A21… 364 d just now Delete mach-589840\":",
            "- row \"mach-589840 Annotation.Read Configuration.Write any Certificate A098F6D8C840… 364 d just now Delete mach-589840\":",
            "- row \"mach-589840 Annotation.Read Configuration.Read any Certificate A098F6D8C840… 30 d just now Delete mach-589840\":",
            "- row \"mach-589840 Annotation.Read Configuration.Read any Certificate A1B2C3D4E5F6… 364 d just now Delete mach-589840\":"),
        new(
            "- row \"<name-1> 8CA19147D4F12D0C… 2026-12-23 2027-01-22 Revoked\":",
            "- row \"<name-1> 8067B2D18B1F6341… 2026-12-24 2027-01-23 Revoked\":",
            "- row \"<name-1> <thumbprint-16>… <date> <date> Revoked\":",
            "- row \"<name-1> 8CA19147D4F1… 2026-12-23 2027-01-22 Revoked\":",
            "- row \"<name-1> 8CA19147D4F12D0C… 2026-12-23 2027-01-22 Expired\":"),
        new(
            "- text: Type 8CA19147 to confirm\n- textbox \"Type 8CA19147 to confirm\":\n  - /placeholder: 8CA19147",
            "- text: Type 80671234 to confirm\n- textbox \"Type 80671234 to confirm\":\n  - /placeholder: \"80671234\"",
            "- text: Type <thumbprint> to confirm\n- textbox \"Type <thumbprint> to confirm\":\n  - /placeholder: <thumbprint>",
            "- text: Type 8CA19147 to revoke\n- textbox \"Type 8CA19147 to confirm\":\n  - /placeholder: 8CA19147",
            "- text: Type delete to confirm\n- textbox \"Type delete to confirm\":\n  - /placeholder: delete"),

        // The key-encryption keys of a project that a test made.
        new(
            "- term: Key name\n- definition: kek-d96d544d33697b36",
            "- term: Key name\n- definition: kek-29be2d55b2e8323e",
            "- term: Key name\n- definition: <key-name>",
            "- term: Key name\n- definition: kek-2a851f4e9dba89f7",
            "- term: Key name\n- definition: customer-kek"),
        new(
            "- term: Current version\n- definition: \"94922461\"",
            "- term: Current version\n- definition: c4fcd659",
            "- term: Current version\n- definition: <key-version>",
            "- term: Current version\n- definition: 64ef1ec0",
            "- term: Current version\n- definition: none",
            "- term: Previous version\n- definition: c4fcd659"),
        new(
            "- text: Re-wrap of the Standard values complete 1 processed, 0 remaining; target key version 6529e926.",
            "- text: Re-wrap of the Standard values complete 1 processed, 0 remaining; target key version a25c5915.",
            "- text: Re-wrap of the Standard values complete 1 processed, 0 remaining; target key version <key-version>.",
            "- text: Re-wrap of the Hsm values complete 1 processed, 0 remaining; target key version 6529e926.",
            "- text: Re-wrap of the Standard values complete 0 processed, 1 remaining; target key version 6529e926.",
            "- text: Re-wrap of the Standard values running 1 processed, 0 remaining; target key version 6529e926."),
        new(
            "- cell \"Rotate Key version 6529e926\"",
            "- cell \"Rotate Key version a25c5915\"",
            "- cell \"Rotate Key version <key-version>\"",
            "- cell \"Re-wrap Key version 6529e926\"",
            "- cell \"Rotate Key version b7c1e0a9\""),

        // The keys that a test generates, and the timer of a toast that is still open or already closes.
        new(
            "- textbox \"Public key\": -----BEGIN PUBLIC KEY----- MIIBIjANBgkq -----END PUBLIC KEY-----",
            "- textbox \"Public key\": -----BEGIN PUBLIC KEY----- MIIBIjANCgkr -----END PUBLIC KEY-----",
            "- textbox \"Public key\": <public-key>",
            "- textbox \"Public key\"",
            "- textbox \"Key set\": -----BEGIN PUBLIC KEY----- MIIBIjANBgkq -----END PUBLIC KEY-----"),
        new(
            $"\"kty\":\"RSA\",\"n\":\"{new string('a', 342)}\"",
            $"\"kty\":\"RSA\",\"n\":\"{new string('b', 342)}\"",
            "\"kty\":\"RSA\",\"n\":\"<key>\"",
            $"\"kty\":\"RSA\",\"n\":\"{new string('a', 42)}\""),
        new(
            "- text: Label added\n- button \"Close\"\n- progressbar \"93%\"",
            "- text: Label added\n- button \"Close\"",
            "- text: Label added\n- button \"Close\"",
            "- text: Label removed\n- button \"Close\"\n- progressbar \"93%\"",
            "- text: Label added\n- progressbar \"93%\""),
    ];

    // What the mock's data has, the same in every run: its ids, names and versions, the times ago far from an edge, and
    // numbers and texts that look like a value above.
    private static readonly IReadOnlyList<string> Steady =
    [
        "- row \"mach-billing-sync Configuration.Read Configuration.Write Secrets.Read exe.northwind.invoicing.prod Certificate A1B2C3D4E5F6… 19 d 2 months ago Delete mach-billing-sync\":",
        "- row \"ci-pipeline 9F8E7D6C5B4A3928… Expires in 24 d Revoke\":",
        "- textbox \"Type 9F8E7D6C to confirm\":\n  - /placeholder: 9F8E7D6C",
        "- cell \"00000000… Copy to clipboard\":",
        "- definition: obj_01",
        "- definition: kek-2a851f4e9dba89f7",
        "- definition: kek-d2497b3b65d79ea4",
        "- definition: kek-d85e48f439efe21d",
        "- term: Current version\n- definition: 64ef1ec0",
        "- term: Current version\n- definition: c83b2423",
        "- term: Current version\n- definition: 3fe9fcb3",
        "- term: Current version\n- definition: 3623915a",
        "- term: Current version\n- definition: 0f1e2d3c",
        "- cell \"Rotate Key version b7c1e0a9\"",
        "- link \"v3 current 2 months ago\"",
        "- time: in 2 weeks",
        "- time: 2 hours ago",
        "- time: in 18 hours",
        "- time: in 15 minutes",
        "- time: 15 days ago",
        "- time: 2 days ago",
        "- textbox \"Filter\":\n  - /placeholder: Subjects",
        "- text: mach-runner",
        "- text: Loaded 16 annotations, 2 of 7 types\n- progressbar \"40%\"",
        "- text: 1 to create, 499 unchanged, 1 failed",
        "- text: 10.0.100.1 10.12.2026.4 1/12/23/2026",
        "- text: \"timeout 16:14 GMT+1\"",
        "- region \"Notifications (F8)\":\n  - list",
    ];

    // Two recordings of one commit have the same line, whatever the clock and the generator of the ids gave.
    [Test]
    public async Task AValueThatChangesInEveryRun_ReadsTheSameInTwoRecordings()
    {
        var problems = Samples
            .SelectMany(sample => new[] { sample.First, sample.Second }.Select(line => (Line: line, Normalized: RecordingProfile.Normalize(line), Expected: sample.Normalized)))
            .Where(item => item.Normalized != item.Expected)
            .Select(item => $"{item.Line}{Environment.NewLine}    gives    {item.Normalized}{Environment.NewLine}    and not  {item.Expected}")
            .ToList();

        await Assert.That(problems).IsEmpty().Because(string.Join(Environment.NewLine, problems));
    }

    // The same line after a real change (another text, name, state, count, format or zone, a value that is gone, an id of
    // the mock's data in place of a new one) is another line.
    [Test]
    public async Task AChangeBesideTheValue_StaysVisible()
    {
        var problems = Samples
            .SelectMany(sample => sample.Changes.Select(change => (Change: change, sample.Normalized)))
            .Where(item => RecordingProfile.Normalize(item.Change) == item.Normalized)
            .Select(item => $"{item.Change} is hidden: it reads {item.Normalized} too")
            .ToList();

        await Assert.That(problems).IsEmpty().Because(string.Join(Environment.NewLine, problems));
        await Assert.That(Samples.Where(sample => sample.Changes.Length == 0)).IsEmpty();
    }

    [Test]
    public async Task WhatIsTheSameInEveryRun_StaysAsItIs()
    {
        var problems = Steady
            .Select(line => (Line: line, Normalized: RecordingProfile.Normalize(line)))
            .Where(item => item.Normalized != item.Line)
            .Select(item => $"{item.Line} became {item.Normalized}")
            .ToList();

        await Assert.That(problems).IsEmpty().Because(string.Join(Environment.NewLine, problems));
    }

    // Without any one pattern, at least one line above no longer gives its text: a pattern that nothing here needs is not
    // tested, or another one does its work.
    [Test]
    public async Task EachPattern_HasItsLine()
    {
        var patterns = RecordingProfile.Load().Output.Normalize;

        var problems = patterns
            .Where(pattern => !IsNeeded(patterns.Where(other => !ReferenceEquals(other, pattern)).ToList()))
            .Select(pattern => $"{pattern.Pattern} -> {pattern.Replacement}")
            .ToList();

        await Assert.That(patterns).IsNotEmpty();
        await Assert.That(problems).IsEmpty().Because(string.Join(Environment.NewLine, problems));

        static bool IsNeeded(IReadOnlyList<OutputNormalizer> others) => Samples.Any(sample =>
            RecordingProfile.Normalize(sample.First, others) != sample.Normalized
            || RecordingProfile.Normalize(sample.Second, others) != sample.Normalized);
    }

    // Lines of a snapshot (or a URL) as two runs have them, what both become, and the same lines after real changes of the
    // page, each of which becomes something else.
    private sealed record Sample(string First, string Second, string Normalized, params string[] Changes);
}
