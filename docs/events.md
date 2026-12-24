# Events: pull, stream, and durable consumers

`client.Events` wraps the Events API — every change in the tenant, delivered as
[CloudEvents](https://cloudevents.io/): pull retained events page by page
(`GET /v1/events`), subscribe to the live Server-Sent Events stream
(`GET /v1/events/stream`), or let a durable consumer track the position and
hand leased batches to competing workers (`client.Events.Batch`, see
[Durable consumers](#durable-consumers-leased-batches)).

```csharp
var page = await client.Events.Pull(new EventQuery
{
    Filter = Maybe.From(EventFilter.OfType<SourceEntryEvent>(e => e.WithSource("products"))),
    Limit = 200,
});

page.Tap(p =>
{
    foreach (var evt in p.Items)
        Handle(evt);
    checkpoint.Save(p.Next); // persist only after the page is processed
});
```

Requires a credential with an events scope — see
[authentication.md](authentication.md).

## The model: one record per event type

Every documented event type is a sealed record — 42 of them, grouped under thirteen
abstract family bases — and the concrete type *is* the event type. Consuming
events is pattern matching:

```csharp
switch (evt)
{
    case SourceEntryAdded e:   Sync(e.SourceId, e.EntryKey);  break;
    case SourceEntryDeleted e: Remove(e.EntryKey);            break;
    case SourceEntryEvent e:   Log(e.SourceId);               break; // any other source_entry.*
    case UnknownEvent e:       LogUnknown(e.Type, e.Data);    break;
}
```

An event type this SDK version does not know arrives as `UnknownEvent` — the
envelope fully populated, the payload raw — never silently dropped, so a new
platform event type does not break an old consumer.

The envelope is shared by every record (`Id`, `Type`, `Sequence`, `Source`,
`Subject`, `Time`, `CorrelationIds`, `Actor`); the payload is each record's
primary constructor. Absent optional fields are `Maybe<T>.None`, never null.

## Filters: invalid combinations do not compile

`EventFilter` builds the API's filter grammar fluently, anchored on event
types. Each type only offers the conditions the API accepts for it — the
condition methods are gated on capability markers (`IFilterableBySource` and
friends), so filtering `card_definition.updated` by `sourceId` is a compile
error (CS0311), not a runtime `400`:

```csharp
var filter = EventFilter
    .OfType<SourceEntryAdded>(e => e.WithSource("products", "assets"))
    .OrType<SegmentUpdated>(e => e.WithSegment("summer-sale"));

// (type eq "source_entry.added" and (sourceId eq "products" or sourceId eq "assets"))
//   or (type eq "segment.updated" and segmentId eq "summer-sale")
```

A family base expands to all its members — `OfType<SourceEntryEvent>()` matches
every `source_entry.*` type. For grammar the builder does not model,
`EventFilter.Raw("...")` sends an expression verbatim.

### Endpoint safe names and API versions

Use `WithEndpointName` to filter `DestinationEntryUpdated`,
`DestinationEntryDeleted`, or their `DestinationEntryEvent` family by endpoint
safe name. Combine it with `WithDestination` to scope names to one destination:

```csharp
var filter = EventFilter.OfType<DestinationEntryEvent>(e => e
    .WithDestination("destination-id")
    .WithEndpointName("products", "categories"));

// (type eq "destination_entry.deleted" or type eq "destination_entry.updated")
//   and destinationId eq "destination-id"
//   and (endpoint eq "products" or endpoint eq "categories")
```

Values within one condition use `or`; chained conditions use `and`. Safe-name
matching is exact and case-sensitive. The filter above can match the same
endpoint safe names across API versions. Add `WithApiVersionName("2", "3")`
to restrict it to those version numbers, or `WithApiVersion` to filter by
API-version IDs.

`WithEndpoint` continues to filter by endpoint ID. Endpoint lifecycle events
(`EndpointCreated`, `EndpointUpdated`, and `EndpointDeleted`) support that
ID filter, but do not support `WithEndpointName`.

Only events processed after endpoint filtering was enabled can match an
`endpoint` condition. Older events are not backfilled, even when their payload
already contains `Endpoint`. Updating the SDK does not change this. Existing
SDK versions can send the same expression with `EventFilter.Raw` once the
backend supports it.

## Managed tag lists and values

The SDK maps all six managed-tag events to records:

| Wire type | Record | Family |
| --- | --- | --- |
| `managed_tag_list.created` | `ManagedTagListCreated` | `ManagedTagListEvent` |
| `managed_tag_list.updated` | `ManagedTagListUpdated` | `ManagedTagListEvent` |
| `managed_tag_list.deleted` | `ManagedTagListDeleted` | `ManagedTagListEvent` |
| `managed_tag_value.added` | `ManagedTagValueAdded` | `ManagedTagValueEvent` |
| `managed_tag_value.updated` | `ManagedTagValueUpdated` | `ManagedTagValueEvent` |
| `managed_tag_value.deleted` | `ManagedTagValueDeleted` | `ManagedTagValueEvent` |

Both families expose `ManagedTagId` from `Occtoo.ManagedTags`. List creation and
update records contain metadata without values. `TagType` is the list's
`Maybe<ManagedTagType>`; the inherited `Type` remains the CloudEvent name.
Unknown future list kinds yield `TagType = None`.

Value records preserve `Key` and `ParentKey` as opaque strings. Addition and
update records expose `Content` as `Maybe<ManagedTagValueContent>`: pattern match
on `TextValue` or `LocalizedValue`, just as for managed-tag reads. Localized
content replaces all stored translations, including removals. Empty text and
empty translation objects remain present content.

Use `WithManagedTag` to select lists and `WithSubject` to select an exact,
case-sensitive value key. Include both families when maintaining a copy of
values:

```csharp
using Occtoo.Events;
using Occtoo.ManagedTags;

var tagId = ManagedTagId.From(Guid.Parse("42f3cce5-a2b8-4cf9-9c2e-8c07a2ced339"));
var filter = EventFilter
    .OfType<ManagedTagListEvent>(e => e.WithManagedTag(tagId))
    .OrType<ManagedTagValueEvent>(e => e.WithManagedTag(tagId));

var oneValue = EventFilter.OfType<ManagedTagValueUpdated>(e =>
    e.WithManagedTag(tagId).WithSubject("blue"));
```

Deleting a list emits `ManagedTagListDeleted` and updates for detached child
lists, without individual value deletion events. Changing a list's parent emits
`ManagedTagListUpdated` and clears value parent keys without individual value
updates. Discard a deleted list's values and refetch values when its parent
changes. Direct value deletion still emits `ManagedTagValueDeleted`, plus
updates for surviving child values whose parent keys were cleared.

When `ValueTruncated` is true, content was omitted because the public event
exceeded its size budget. Keep your stored content and fetch current state with
`client.ManagedTags.GetValue(tagId, key)` using `read:cards`. The result may be
newer than the event, or the value may already be deleted. See
[managed-tags.md](managed-tags.md) for reads and key validation.

These records work with pull, SSE, durable-consumer batches and
`CloudEvent.Parse` for webhook or queue messages. Only future changes are
emitted; there is no backfill. Unchanged writes emit no events. Handle retries
idempotently and avoid recreating a deleted list from delayed value events.

## Selections and their entries

`SelectionCreated`, `SelectionUpdated` and `SelectionDeleted` share the
`SelectionEvent` family; `SelectionEntryAdded`, `SelectionEntryUpdated` and
`SelectionEntryRemoved` share `SelectionEntryEvent`. `WithSelection` narrows
both, and `WithCardDefinition` the entry events. Entry events carry no values:
[selections.md](selections.md#following-changes) shows how to read them.

## Cursors and checkpointing

A pull page returns `Page<CloudEvent>`: `Items`, `HasMore`, an optional
`Total` (opt in with `EventQuery.IncludeTotal`), and `Next` — an opaque
`PageCursor` that continues the read strictly after the page. Every event also
carries its `Sequence`, and `sequence.AsCursor()` rebuilds a cursor from a
processed event when a stored cursor was lost.

Two rules keep checkpointing correct:

- **Persist a cursor only after its page is processed.** The cursor points past
  the page; saving it earlier loses events on a crash.
- **Persist the filter alongside the cursor.** A cursor is a position in the
  tenant stream, not in a filtered view — resuming the same position with a
  broader filter silently skips events that the old filter excluded.

`PullAll` folds the pagination loop into one `await foreach`, fetching pages
lazily until the retained stream is exhausted — the catch-up path.

### Metadata: the stream's shape without its payloads

`GetMetadata` (`GET /v1/events/metadata`) reports the retained stream — or one
filtered view of it — as positions and a count: `First`, `Latest` (each a
sequence with an optional time), `After` (the pull cursor for the tail), and
the exact `Total`. Three situations call for it:

```csharp
var metadata = await client.Events.GetMetadata(filter);

metadata.Tap(m =>
{
    // Start consuming from "now", skipping history:
    var live = client.Events.Stream(new EventStreamOptions { Filter = filter, After = m.After });

    // Measure consumer lag: my checkpoint vs. m.Latest.

    // Detect an expired checkpoint: a stored cursor before m.First means the
    // gap was dropped from retention — decide whether to resync or accept it.
});
```

All values are absent (and `Total` is `0`) when nothing retained matches the
filter.

A runnable checkpointing consumer lives at
[`examples/Occtoo.Sdk.Examples.Events.Pull`](../examples/Occtoo.Sdk.Examples.Events.Pull):
a worker that drains new events page by page, persists the cursor (with its
filter) after each processed page, and resumes exactly there after a restart.

## Streaming

`Stream` subscribes to the live SSE stream and yields events as they occur:

```csharp
await foreach (var evt in client.Events.Stream(new EventStreamOptions
{
    Filter = Maybe.From(EventFilter.OfType<SourceEntryEvent>()),
    After = checkpoint.Load(),
}, stoppingToken))
{
    Handle(evt);
}
```

Dropped connections are re-established automatically with jittered exponential
backoff (`InitialReconnectDelay` doubling to `MaxReconnectDelay`, reset once
connected), resuming via the SSE `Last-Event-ID` convention exactly after the
last delivered event — no events lost, none replayed. Heartbeats are consumed
internally. With no `After`, the stream starts at the current tail; combine
`PullAll` (catch up) with `Stream` (follow) for a full replay-then-follow
consumer.

The SSE parsing is the in-box `System.Net.ServerSentEvents` — no extra
dependency, trim- and AOT-safe.

## Destinations: webhooks and queues

Event destinations push the same events to infrastructure you own — a signed
webhook, an Azure Service Bus entity, or an Azure Storage Queue. Every
delivery carries one structured CloudEvent identical to what pull and SSE
return, so `CloudEvent.Parse` turns any of them into the same typed records:

```csharp
// An Azure Service Bus or Storage Queue consumer:
CloudEvent.Parse(message.Body.ToMemory())
    .Tap(Handle)
    .TapError(error => logger.LogWarning("Undeliverable event: {Error}", error));
```

Webhook deliveries are signed following the Standard Webhooks convention:
`webhook-id`, `webhook-timestamp`, and `webhook-signature` headers, an
HMAC-SHA256 over `{id}.{timestamp}.{body}` with the destination's `whsec_`
signing secret. `OcctooWebhook.Verify` is the one call a receiving endpoint
needs — constant-time signature check, replay-window enforcement, and typed
parsing in one:

```csharp
app.MapPost("/webhooks/occtoo", async (HttpRequest request) =>
{
    using var buffer = new MemoryStream();
    await request.Body.CopyToAsync(buffer);

    return OcctooWebhook.Verify(
            request.Headers[OcctooWebhook.IdHeader],
            request.Headers[OcctooWebhook.TimestampHeader],
            request.Headers[OcctooWebhook.SignatureHeader],
            buffer.ToArray(),
            signingSecret)   // the whsec_ value from creating the destination
        .Tap(delivery => Handle(delivery.Event))
        .Finally(result => result switch
        {
            { IsSuccess: true } => Results.NoContent(),
            { Error: AuthenticationError } => Results.Unauthorized(),
            _ => Results.BadRequest(),
        });
});
```

Two details matter in a real receiver:

- **Verify the raw bytes exactly as received.** Deserializing and
  re-serializing the body changes it, and the signature no longer matches.
- **`WebhookDelivery.Id` is stable across retries** — the same logical
  delivery keeps the same id, which makes it the idempotency key for at-least-
  once processing.

During signing-secret rotation the signature header may carry several
space-separated signatures; the delivery is authentic when any matches.

### Managing destinations

`client.Events.Destinations` creates and runs them (`/v1/event-destinations`,
`read:eventdestinations` / `write:eventdestinations`). The filter is the same
`EventFilter` pull and SSE take; every branch must name an event type, which
`OfType<T>` guarantees. Only events after a destination becomes active reach it.

```csharp
var created = await client.Events.Destinations.Create(
    CreateEventDestination.Webhook("Orders hook", new Uri("https://hooks.example.com/occtoo"),
        EventFilter.OfType<SourceEntryEvent>()));

// Shown once: store it, then pass signingSecret.Value to OcctooWebhook.Verify.
var signingSecret = created.Value.SigningSecret.GetValueOrThrow();

await client.Events.Destinations.Verify(created.Value.Destination.Id);
```

| Factory | Starts as | Configuration |
|---|---|---|
| `CreateEventDestination.Webhook(name, endpoint, filter)` | `PendingVerification` | An HTTPS endpoint; returns the signing secret |
| `CreateEventDestination.AzureStorageQueue(name, connectionString, queueName, filter)` | `Active` | `AzureConnectionString`, stored encrypted and never returned |
| `CreateEventDestination.AzureServiceBus(name, connectionString, entityName, filter)` | `Active` | `AzureConnectionString` and a queue or topic name |
| `CreateEventDestination.DurableConsumer(name, filter)` | `Active` | None; read it with `client.Events.Batch` |

- **`Verify`** sends the CloudEvents handshake (an `OPTIONS` request with `WebHook-Request-Origin`) and activates the webhook when its endpoint allows the origin. A failed handshake is a `ValidationError`; a webhook that isn't pending verification is a `ConflictError`.
- **`Update(destination.Edit().WithName(…).WithFilter(…))`** changes only what you set. A new webhook endpoint (`WithWebhookEndpoint`) returns the webhook to `PendingVerification`; new Azure connection details (`WithAzureStorageQueue` / `WithAzureServiceBus`) cancel pending deliveries.
- **`Pause`** cancels a push destination's pending deliveries and stops a durable consumer handing out batches; **`Resume`** restarts delivery. A push destination skips what happened while paused, while a durable consumer continues where it stopped. Pausing a destination that isn't active, or resuming one that isn't paused, is a `ConflictError`.
- **`Delete`** cancels pending deliveries and succeeds even when the destination is already gone.
- **`ListDeliveries`** shows a push destination's recent deliveries, newest first, with attempts, the last response status and error. Delivered and cancelled deliveries are kept for an hour, dead-lettered ones for seven days.

`AzureConnectionString` and `WebhookSigningSecret` print as `***`; read
`.Value` where the raw string is needed.

`client.Events.ListTypes()` lists the published event types with their schema
version, schema URL and the properties a filter can narrow them by.

## Durable consumers: leased batches

Pull and SSE leave the position to the caller — persist a cursor, resume from
it. A **durable consumer** is an event destination that keeps the position
server-side instead: any number of stateless workers pull *leased* batches
from it and acknowledge each one, and Occtoo commits the position as the
contiguous prefix of acknowledged work. The destination (and its filter) is
created in Occtoo; `client.Events.Batch` is the worker's side:

```csharp
var destination = EventDestinationId.From(destinationGuid);
EventWorkerId worker = $"{Environment.MachineName}-1";

while (!stoppingToken.IsCancellationRequested)
{
    var pulled = await client.Events.Batch.Pull(destination, worker, cancellationToken: stoppingToken);

    if (pulled.IsFailure)            { await BackOff(pulled.Error); continue; }
    if (pulled.Value.HasNoValue)     { await Task.Delay(idle, stoppingToken); continue; } // caught up

    var batch = pulled.Value.Value;
    var outcome = TryHandle(batch.Events) ? EventBatchOutcome.Ok : EventBatchOutcome.Failed;

    await client.Events.Batch.Acknowledge(batch.Lease, outcome, stoppingToken);
}
```

The loop is pull → process → acknowledge, and each step has one rule:

- **Pull** leases up to `EventBatchOptions.Limit` events (1–100, default 20)
  for `LeaseDuration` (1 s–10 min, default 60 s). Nothing to hand out is not
  an error: the result is `Maybe.None` — caught up. Expired and failed
  batches are redelivered before new work.
- **Process** idempotently. Delivery is at-least-once: a lease that expires
  before its acknowledgement is handed to another worker, so the same batch
  can be processed twice. `CloudEvent.Id` is stable across redeliveries —
  key deduplication on it.
- **Acknowledge** with the batch's `Lease`: `Ok` commits the batch, `Failed`
  requeues it at once for redelivery (to any worker). The lease carries the
  destination it came from, so an acknowledgement cannot land on the wrong
  durable consumer; a worker that hands processing elsewhere can persist the
  three lease values and rebuild it there.

### Worker ids

The worker id is required, because the API's default is a trap: a pull from a
worker that still holds a lease *resumes* that lease (pulling again before
acknowledging means the previous batch was abandoned), and an omitted id makes
every anonymous puller one identity — so two workers without ids would hand
each other's batches back and forth. `EventWorkerId` (at most 200 characters)
should be:

- **unique per concurrently running loop** — one process running four loops
  needs four ids;
- **stable across restarts** — a pod name plus a loop index, say. A restarted
  worker then resumes its own abandoned lease at once instead of waiting for
  it to expire.

### Attempts, generations, and stale acknowledgements

`EventBatch.Attempt` counts deliveries: `1` the first time, higher once a
lease expired, was failed, or was abandoned. A batch that keeps coming back
holds the committed position behind it forever, so past a threshold park it
(write it to a dead-letter store) and acknowledge it `Ok` instead of failing
it again — the example below does exactly that.

Every redelivery also raises the lease's `Generation`, which fences the
acknowledgement: one for an older generation succeeds with status `Stale` and
commits nothing. `Stale` is not an error — the worker just no longer owns the
batch — but a lease that routinely goes stale is shorter than the processing
it covers; raise `LeaseDuration`. The SDK logs every stale acknowledgement as
a warning.

`EventBatchAcknowledgement.Committed` is the durable consumer's committed
position after the acknowledgement — every event up to and including it is
acknowledged. It stays behind any older batch another worker still holds.

### Failures

| Result | Meaning | What a worker does |
|---|---|---|
| `Maybe.None` | Caught up | Wait, pull again |
| `ConflictError` | The durable consumer is paused (or its stored filter is no longer valid) | Wait for it to be resumed; leased batches can still be acknowledged |
| `RateLimitError` | The durable consumer's window of leased-but-unacknowledged events is full | Back off; it clears as batches are acknowledged or expire |
| `ValidationError` | The destination is not a durable consumer, or an option is out of range | Fix the configuration |
| `NotFoundError` | No such destination (or it was deleted) | Fix the configuration |
| `ForbiddenError` | The credential lacks `read:events` | Request `OcctooScopes.ReadEvents` — the pull- and SSE-only scopes do not cover durable consumers |

Pull and acknowledge are both safe to send twice, so the client's built-in
retries cover them like reads: a resent pull resumes the worker's own lease,
and a resent acknowledgement changes nothing — a resent `Ok` reads `Stale`,
a resent `Failed` reads `Requeued` again until the batch is handed out anew.

A runnable worker service lives at
[`examples/Occtoo.Sdk.Examples.Events.Batch`](../examples/Occtoo.Sdk.Examples.Events.Batch):
several competing loops with stable worker ids, parking of batches that keep
failing, and a back-off per failure type.

## The exception to the no-throw rule

`Pull` returns `Result<Page<CloudEvent>, OcctooError>` like the rest of the
SDK. The two enumerables — `PullAll` and `Stream` — cannot: an
`IAsyncEnumerable` has no failure track. They retry and reconnect through
transient failures internally, and throw `OcctooEventsException` (carrying the
typed `OcctooError`) only for failures no retry can fix — a revoked credential,
an invalid filter. Caller cancellation surfaces as
`OperationCanceledException`, as everywhere.

Long-lived streams are why the SDK's `HttpClient` runs with an infinite
client-level timeout: `OcctooClientOptions.Timeout` is enforced per request —
and, for streams, bounds only connection establishment.
