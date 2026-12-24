# Selections

A selection is a named, reusable description of what to read from a card
definition: which card properties, limited to which segments, with which
related cards. Occtoo tracks every selection and raises an event when an entry
enters it, changes in it or leaves it. An integration that sends data
somewhere needs three things, all here: manage the selection, read its
entries, and follow its events.

`client.Selections` wraps `/v1/selections`. Reads need `read:destinations`,
writes `write:destinations`.

## Managing selections

```csharp
using Occtoo.Selections;

var content = SelectionContent.Of("products")
    .Select("name", "sku")
    .InSegments("summerEdit")
    .WithRelated(
        SelectionRelated.Outbound("productBrand")
            .Named("brand")
            .OnlyFirst()
            .Select("name"),
        SelectionRelated.Inbound("variantProduct")
            .Named("variants")
            .Select("size", "ean")
            .OrderedBy("size"));

await client.Selections.Create(new CreateSelection("webshopProducts", "Webshop products", content));
```

- **Id:** a lowercase letter, then letters and digits, up to 256 characters. It can't change later, and a taken one is a `ConflictError`.
- **Segments:** `InSegments` keeps cards in at least one of the segments, `NotInSegments` leaves out cards in any of them. Both take segment ids of the card definition at that level.
- **Related cards:** `Outbound` follows a relation definition from its source to its target, `Inbound` the other way. The cards are read under `Named`, or the relation definition's id. `OnlyFirst` takes one card, `OrderedBy` picks the order, and `WithRelated` goes a level deeper.
- **Limits:** 1000 card properties and 100 related steps in all, 6 levels deep.

The card id is always read, so don't select `id`. An unknown card definition,
card property, relation definition or segment is a `ValidationError`.

`Update` replaces the name and the whole content. The `ETag` is optional, on
`Delete` too: with it, a change someone else made since is a `ConflictError`;
without it the last write wins.

```csharp
var selection = (await client.Selections.Get("webshopProducts")).Value;

await client.Selections.Update(selection.Id,
    new UpdateSelection(selection.Name, selection.Content.Select("price"), selection.ETag));
```

`Revision` starts at 1 and goes up by one when the content changes, not when
only the name does. `Delete` removes the selection for good and succeeds when
it is already gone.

## Reading entries

`ListEntries` reads everything in the selection, a page at a time, in entry id
order:

```csharp
var query = new SelectionEntryListQuery { Limit = 200 };   // 1 to 500, default 50
while (true)
{
    var read = await client.Selections.ListEntries("webshopProducts", query);
    if (read.IsFailure)
        return read.Error;

    foreach (var entry in read.Value.Entries.Items)
        Send(entry);

    if (!read.Value.Entries.HasMore)
        break;

    query = query with { After = read.Value.Entries.Next };
}
```

A page can be shorter than the limit, or empty, and still have more after it,
so go by `HasMore`, not by the number of items.

`GetEntries` reads up to 500 entries by id. It returns one item per id, in the
requested order; an entry that is not in the selection has no `Content`. It
changes nothing, so the SDK resends it after a transient failure like any read.

```csharp
var read = await client.Selections.GetEntries("webshopProducts", ["chair-1", "table-2"]);
```

- **Values:** `Content.Values` holds the same `PropertyValue` union as other reads, one value per language for a localized property. Occtoo sends no property type here, so every number is a `DecimalValue` and a timestamp is ISO 8601 text.
- **Related entries:** `Content.Related["brand"]` holds the entries of the step with that name, in its order.
- **Failures:** an unknown selection is a `NotFoundError`. A response over 8 MiB is a `ValidationError`: take fewer entries. A credential without the scope, or one that an access policy restricts, is a `ForbiddenError`.

## Following changes

The events are typed like all others and work with pull, SSE, durable
consumers and `CloudEvent.Parse`:

| Wire type | Record | Payload |
|---|---|---|
| `selection.created` | `SelectionCreated` | `SelectionId`, `Revision` |
| `selection.updated` | `SelectionUpdated` | `SelectionId`, `Revision` |
| `selection.deleted` | `SelectionDeleted` | `SelectionId` |
| `selection_entry.added` | `SelectionEntryAdded` | `SelectionId`, `CardDefinitionId`, `EntryId`, `Version` |
| `selection_entry.updated` | `SelectionEntryUpdated` | the same, and `ChangedProperties`: empty when the change came through a related card |
| `selection_entry.removed` | `SelectionEntryRemoved` | the same as added, and `Reason`: `deleted` or `segments` |

```csharp
var filter = EventFilter
    .OfType<SelectionEvent>(e => e.WithSelection("webshopProducts"))
    .OrType<SelectionEntryEvent>(e => e.WithSelection("webshopProducts"));
```

Entry events carry no values: read them with `GetEntries`. `Version` rises per
selection and entry, and gaps are normal.

To start, subscribe first, then read all entries. When `TrackedRevision`
equals `Revision` on the first page, every change after that call gives an
event; when it doesn't, wait and read again. A new selection, or a change of
its properties or related cards, raises no entry events, so read all entries
again when `Revision` goes up.
