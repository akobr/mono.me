# 42.Testing.UI.Automation.Review.Anthropic

The **Claude** reviewer of the 42 UI automation framework's recordings. In recording mode with `Recording:Review:Enabled`, each recorded test that passed gets `review.json`: for each step of its test case, whether the verifications the recording made back what the step promises, with the evidence (the verifications, quoted) and the gaps (what nothing checks).

- One call of the Messages API per case: the reviewer's instructions as a cached system prompt, the case and the recording as the message, the answer as JSON of a fixed schema (structured outputs), adaptive thinking at the configured effort, and server-side fallbacks for a policy decline.
- The runtime's checks decide what needs no model (a step the test does not narrate, a step without a verification); a reviewer that fails leaves the checks and its error, never a failed test.

Register it in the project's setup, and give it the Claude API key (only in user secrets or `UITESTS_Recording__Review__Anthropic__ApiKey`):

```csharp
public IReadOnlyList<IRecordingReviewerProvider> RecordingReviewerProviders { get; } = [new AnthropicRecordingReviewerProvider()];
```

```json
{ "Recording": { "Enabled": true, "Review": { "Enabled": true, "Anthropic": { "Model": "claude-sonnet-5-5" } } } }
```

Documentation: [UI Automation](https://github.com/akobr/mono.me/blob/main/docs/Libraries/Testing/UI.Automation/readme.md), section "QA review".
