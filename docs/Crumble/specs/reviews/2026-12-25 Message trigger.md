# Message trigger

## Overview

This review covers [the plan](../2026-12-25%20Make%20the%20message%20trigger%20run%20crumbs%20from%20a%20queue.md) for issue 424-195, step 4 of milestone 3 in [planning.md](../../planning.md). `AddMessageActions()` starts the polling with each silo. A message runs the crumbs of its queue, as text or as a `MessageModel`, and is deleted when all of them succeeded. When only some fail, only those run again. A message that keeps failing ends in the poison queue. The Playground shows both, and an integration test covers it on Azurite.

The code follows the plan. What the code review changed is marked in the sections and listed at the end.

**What is different for a user:** there was no working trigger before, so nothing breaks. The public types of the polling grains are gone, and two defaults have changed: `PoolingMaxInterval` is 1 minute instead of 15, and `BatchSize` is the number of processors instead of 32.

## What Was Done

### 1. Each silo polls the queues of its crumbs

As planned. `MessageActionPoolingGrain`, `MessageActionPoolingStartupGrain`, their interfaces and `MessagePoolingState` are removed. `MessageActionsBootstrap`, `MessageQueuePolling` and `MessageProcessor` take their place, all internal. The package needs `Microsoft.Orleans.Runtime` (new in `Directory.Packages.props`) for the lifecycle of the silo, and no longer the reminders.

Two additions from the code review:

- **A call to a storage has two seconds after the stop** (`StoppingCalls`). That goes for the receive, and for the calls that settle a message. The plan let them run to their end, because a receive that is cut can have hidden messages that nobody runs. But a queue that does not answer then took the whole shutdown from the silo, and no other grain was deactivated in an orderly way. The crumbs themselves still have the whole shutdown.
- **The polling starts without the execution context of the start.** An activity of the start of the application would otherwise be the parent of all messages, as long as the silo runs.

### 2. `AddMessageActions()`

As planned, in `EntryPoint.cs`, with `MessagePoolingSettingsValidator` for the settings and `MessageQueues` for the names of the queues.

- `PoolingMaxInterval` also has an upper limit, one day.
- Settings that change while the silo runs and are not valid leave the last valid ones, with an error in the log. That now includes a text that the configuration cannot convert.

### 3. One message

As planned, with two changes from the code review:

- **A message that expires has its last delivery earlier.** The plan compared only with the moment when it is visible again. But it is received only by the next poll, and could expire before that without the poison queue. Now `PoolingMaxInterval` and one response timeout count too, because a crumb can hold up the next poll. The price is one retry less for such a message.
- **When it cannot be read which crumbs are left** and the message would expire, it goes to the poison queue at once, as it does after its last delivery.

Two more details:

- A message that is gone when its crumbs have ended gives a warning, and nothing is saved for it. Once it is no longer hidden, the same answer of the service can mean that another silo has received it. Then it is saved that no crumb is left, so that the other silo runs none again, and the warning names the `VisibilityTimeout`.
- Each run of a crumb gets a scope of its own from the service container. This matters for triggers that are registered by hand: a grain had the scope of its activation, but the poller is no grain.

### 4. Where the crumbs that are left are saved

As planned: `MessageProgressGrain` with the state `MessageProgress`.

**Found in the Playground:** Redis keeps an empty record after a grain has cleared its state, one for each message that failed once. `DeleteStateOnClear` turns that off. The Playground sets it, and `architecture.md` names it.

### 5. Limits, which the documentation names

All five are in `architecture.md`, and those that every user meets in `events.md`. The code review added one: a crumb that outlives the shutdown of its silo takes the time from the other grains.

### 6. Telemetry

As planned.

### 7. The Playground

As planned. Checked by hand under Aspire, with three silos:

| Step | Result |
|---|---|
| `POST /dev/messages` | The crumb runs within a second, the message is deleted, nothing is stored in Redis |
| `POST /dev/messages/failing` | The crumb that succeeds runs once, the other one three times. After 76 seconds the message is in `failing-messages-poison`, which is created only then, and the record in Redis is gone |
| 240 messages, and one silo is killed after the 80th, twice | All are deleted, none is in a poison queue. The first time 24 of them came again after the visibility timeout of 35 seconds, the second time none had to |

### 8. Tests

As planned, and the integration tests run in their own job `queues` of `Crumble.AllTests.yml`.

| Suite | Before | Now |
|---|---|---|
| `Actions.Message.AzureStorageQueue.Orleans/test` | 3 | 74 |
| `Actions.Message.AzureStorageQueue.Orleans/testint` | none | 7 |
| `Runtime.Orleans/testint` | 62 | 61 |

The code was broken on purpose in more than 50 ways, one at a time. Tests failed for all that matter, some of them only after the code review had added what was missing:

| Broken | A test that fails |
|---|---|
| Deleted when any crumb succeeded, all crumbs run again, or nothing is saved | `Only_the_crumb_that_failed_runs_again` |
| One delivery more | `A_message_that_keeps_failing_goes_to_the_poison_queue_after_its_last_delivery` |
| Deleted before it is sent to the poison queue, or the queue created before the first send | `A_message_that_cannot_go_to_the_poison_queue_stays` |
| Expiry without the pause of the polling, or without the response timeout | `A_message_that_would_expire_before_it_comes_again_goes_to_the_poison_queue_after_its_first_failure` |
| A crumb that this silo does not have counts as done | `A_message_waits_for_a_crumb_that_only_another_silo_has` |
| Messages, or the crumbs of one, run one after another | `The_messages_of_a_poll_run_at_the_same_time`, `A_message_stays_until_its_last_crumb_has_ended` |
| The stop cuts a call at once, or never | `The_messages_of_a_receive_that_the_stop_meets_still_run`, `A_queue_that_does_not_answer_does_not_keep_the_silo_from_stopping`, `Messages_that_cannot_be_settled_do_not_keep_the_silo_from_stopping` |
| The silo does not wait for its crumbs | `A_silo_waits_for_its_crumbs_and_keeps_which_ones_are_left` (Azurite) |
| Stage `Active` instead of the one after it | `The_polling_starts_after_the_silo_and_stops_before_it` |

### 9. Documentation

As planned. In `events.md` one sentence says that the attribute has the name `[MessageAction]` in the code for now, because the page now describes a trigger that works. The names are still the work of 424-199.

### 10. Out of scope

Unchanged from the plan.

## Code review

Three agents reviewed the change: its lifecycle and concurrency, what happens to a message together with the tests, and the documents with everything around the code. For each of them another one tried to refute the findings with a probe of its own. All 15 findings held, 2 of medium severity and 13 of low, and all are fixed:

- **Medium:** a queue that does not answer took the whole shutdown from the silo (section 1).
- **Medium:** the documentation did not say that a long crumb holds up its queue on its silo, although the plan wanted it.
- A message that expires was lost in two cases (section 3).
- A message that is gone left a record and a wrong error (section 3).
- After a failed send to the poison queue, the error could name a crumb that had succeeded. It now says "not known to have succeeded".
- A changed setting that cannot be converted stopped the polling (section 2).
- Scoped services and the activity of the start (sections 1 and 3).
- Four gaps in the tests: runs one after another, a silo that receives more after its stop, the token of the receive, and a message without a body.
- The sample in `events.md` does not compile (section 9), and this review was missing.

**The fixes were reviewed the same way.** Four more findings held, and are fixed too:

- **Medium:** only the receive had the two seconds after the stop. A delete without an answer still took the whole shutdown.
- **Medium:** a message that expires was still lost when another crumb held up the next poll.
- After a "not found" for the delete, the record of a message was cleared that another silo could still have.
- A receive that was cut in its second attempt logged an error.

**And so were these.** Two findings of low severity were left, both about words: the log did not name the `VisibilityTimeout` as the reason when another silo had received a message, and `architecture.md` said that a silo waits only two seconds for a grain storage that hangs. The trigger does, but Orleans waits for the grain that writes. Both are corrected.

This round also measured the stop of a real silo with 20 grains that save when they are deactivated, and a shutdown timeout of 30 seconds:

| What does not answer | The stop takes | Grains that saved |
|---|---|---|
| Nothing is wrong, no message | 0.5 s | 20 |
| Receive | 2.4 s (before the fixes the whole shutdown) | 20 (before 0) |
| Delete | 2.3 s (before 30 s) | 20 (before 0) |
| Poison queue | 2.3 s | 20 |
| Nothing is wrong, a crumb runs for 5 more seconds | 5.7 s, and its message is deleted | 20 |

**CodeRabbit** had five comments on the pull request, all minor. Four were right and are fixed, the last one only after a second look:

- Settings that become invalid while the silo starts could leave a queue without its polling. The pollings are now created in the start itself, so the start fails.
- After a failed send to the poison queue, the next delivery of a message that expires ran the crumbs again that had succeeded. What is left is saved now, but not when it could not be read before, because that would replace a correct record.
- `events.md` did not say what happens to a message that expires.
- When it could not be read which crumbs are left, the record of a message in the poison queue was not cleared. It was first refused, because the storage would not answer the next call either. A probe on an Orleans cluster showed that this is wrong: its storage failed for only two reads, and the record stayed for good. Now the record is cleared.

One is not done:

- **Merge what two deliveries of a message save at the same time**, instead of keeping the last one. This happens only when a delivery takes longer than the `VisibilityTimeout`. Then its crumbs already run twice at the same time, and a merge would only save one more run. To merge only the crumbs that are left would even lose one: while a deployment adds a crumb, two silos know different crumbs, and what both have left can be nothing, although the new crumb has failed. A right merge needs the crumbs that have succeeded in the record too, which is too much for settings that the silo warns about.

**Grok Bot** reviewed the same commit as CodeRabbit: nothing that blocks, six points and eight small ones. Each was checked against the code. Fixed:

- When only the record could not be cleared, the log had an error that the message comes again, although it was deleted. It is a warning about the record now.
- `events.md` did not name `DeleteStateOnClear`. The default is off in Redis, Azure Table storage, Cosmos DB, DynamoDB and ADO.NET, and on in Azure Blob storage.
- `architecture.md` now also says that the poison queue can get a message twice, that the two seconds after the stop are for each call, and what a long `PoolingMaxInterval` does to messages that expire.

Not changed:

- An empty record that comes back when another silo has finished the message: the known rest below.
- One limit for all calls after the stop. Crumbs can run much longer than two seconds after it, and their message could then not be deleted.
- The first read of the settings without a `catch`: that is on purpose, because the start of the silo must fail.
- The warning about the `VisibilityTimeout` after a changed setting: the log names it when a message really was visible too early.
- `ActivityKind.Consumer`: right for a queue, but all three triggers use `Producer`, so they should change together.
- The source of the stop token that is not disposed, the `QueueServiceClient` that a silo without message crumbs needs too, a shorter call in `StoppingCalls`, the static state of the test crumbs, and the attribute's name in `events.md` (424-199): no effect on a user, or already documented.

**A known rest:** when the crumbs of a message run longer than its `VisibilityTimeout`, an empty record can stay in the grain storage. The silo warns about such settings when it starts.

## Not checked

- A real storage account. One difference to Azurite is known: for a receipt that is no longer valid the service answers 404 by its documentation, and Azurite 400. Only the unit tests cover the 404.
- The Base64 handler `QueueClientOptions.MessageDecodingFailed`. That one wrong message fails the whole poll was seen in a probe.
