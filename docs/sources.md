# Sources: typed ingest

`client.Sources` wraps the typed ingest endpoint,
`POST /v1/sources/{sourceId}` — JSON values validated against the source's property
configuration and queued for asynchronous processing.

```csharp
var entry = SourceEntry.WithId("sku-123")
    .WithLocalizedText("name", "Blue chair", "en")
    .WithDecimal("price", 100.111m)
    .WithBoolean("inStock", true)
    .WithTimestamp("publishedAt", DateTimeOffset.UtcNow)
    .WithList("tags", "summer", "sale");

var outcome = await client.Sources
    .IngestEntries(SourceId.From("products"), [entry])
    .Tap(receipt => logger.LogInformation(
        "accepted {Count} entries, correlation {Id}",
        receipt.AcceptedEntryCount, receipt.CorrelationId.Value))
    .TapError(error => logger.LogWarning("rejected: {Error}", error));
```

Requires a tenant-level application credential with the `write:sources` scope —
see [authentication.md](authentication.md).

## The model

Identifiers are value objects that enforce the API's rules at construction:
`SourceId` (non-empty), `EntryId` and `PropertyId` (1–256 characters;
property ids are lowercased, the way Occtoo stores them), and `LanguageCode`
(ISO-based: `en`, `sv-SE`, `en_GB`, `zh-Hans-CN`, normalized casing). `From` throws for
invalid input, `TryFrom` reports it — use the latter for untrusted data.

The builder's signatures take these types — `WithText(PropertyId, string)`,
`WithLocalizedText(PropertyId, string, LanguageCode)` — and each identifier also
converts implicitly from a string *through the same validation*, so the example
above compiles from literals while `"english"` as a language or a 300-character
property id still fails at the call site, before any round trip.

`SourceEntry.WithId` returns an `EntryPropertyBuilder<SourceEntry>`, the same builder `AssetUpload.From*` returns — see [assets.md](assets.md#properties). It converts to a `SourceEntry` implicitly, or through `Build()`.

Values are a closed union, `PropertyValue`, matching exactly what the endpoint
accepts:

| Factory | JSON on the wire | Source property type |
|---|---|---|
| `PropertyValue.Text("...")` | string | `Text` / `LocalizedText` |
| `PropertyValue.Integer(10)` | number | `Integer` |
| `PropertyValue.Decimal(100.111m)` | number | `Decimal` |
| `PropertyValue.Boolean(true)` | boolean | `Boolean` |
| `PropertyValue.Timestamp(when)` | ISO 8601 string | `Timestamp` |
| `PropertyValue.List("a", "b")` | array of strings | `List` / `LocalizedList` |
| `PropertyValue.Clear` | `null` | clears a configured property |

Occtoo stores a `Decimal` property as a double, so a decimal beyond double
precision is rounded.

Implicit conversions cover the common cases, so `new EntryProperty(id, "text")`
and `new EntryProperty(id, 100.5m)` also work. The builder
(`SourceEntry.WithId(...).With*(...)`) is the ergonomic path; the records
underneath (`SourceEntry`, `EntryProperty`) are there when you are mapping from
your own model.

Localized properties (`WithLocalizedText`, `WithLocalizedList`) require a
language; non-localized ones reject it. The same property id may repeat across
distinct languages.

## What comes back

Success is an `IngestReceipt`: the batch `CorrelationId` (keep it — it is what
diagnostics and support work from), the source, the accepted entry count, the
UTC acceptance time, and `NewProperties` — properties the source did not know,
with the types Occtoo inferred from your values.

Acceptance (`202`) means the whole batch passed validation and was queued.
Processing is asynchronous: entries and newly inferred properties may not be
visible immediately. **Do not retry an accepted batch because data is not
visible yet.**

## What can go wrong

Everything returns `Result<IngestReceipt, OcctooError>` — see
[errors.md](errors.md) for the hierarchy. The mapping for this endpoint:

| Response | Error | Retry? |
|---|---|---|
| `400` | `ValidationError` with per-path `Failures` | No — fix the payload |
| `401` | `AuthenticationError` | No — fix the credential |
| `403` | `ForbiddenError` (scope or source grant missing) | No — grant access |
| `404` | `NotFoundError` (source cannot be resolved) | No — fix the id |
| `409` | `ConflictError` (source is being purged) | Later |
| `429` | `RateLimitError` with `RetryAfter` | Yes — honour the delay |
| `5xx` | `ServerError` | Yes — with backoff |
| unreachable / timed out | `NetworkError` / `TimeoutError` | Yes — with backoff |

Validation is all-or-nothing: a `400` means nothing was accepted, and
`ValidationError.Failures` names the offending request paths.

## Deleting entries

`SourceEntry.Delete(id)` deletes an entry. Deletions carry no properties and
share a batch with upserts:

```csharp
await client.Sources.IngestEntries("products",
[
    SourceEntry.WithId("sku-123").WithDecimal("price", 99m),
    SourceEntry.Delete("sku-obsolete"),
]);
```

Like upserts, deletions are queued: acceptance means the batch passed
validation, not that the entry is gone yet. An entry id should appear once per
batch.

## Batch size

Occtoo recommends at most 1000 entries per request
(`SourcesClient.RecommendedMaxEntriesPerRequest`). The SDK does not reject
larger batches — the limit is a recommendation, not a contract — but splitting
keeps ingestion performing well.

## Managing sources and properties

The same client manages source metadata — `/v1/sources` and
`/v1/sources/{sourceId}/properties`. Reads need `read:sources`, writes
`write:sources`; an application credential also needs a grant for the source
(`source:{id}`), or `sources` for all of them, which creating a source
requires.

```csharp
await client.Sources.Create(new CreateSource("products", "Products"))
    .Bind(_ => client.Sources.UpsertProperty("products", "tags",
        new UpsertSourceProperty("Tags") { Type = SourcePropertyType.List, Delimiter = Delimiter.From(",") }));
```

`CreateSource.Type` sets the kind of source, `Generic` when left out; asset uploads need `SourceType.Media`.

`Update` changes only the fields you set (an empty `Description` clears it),
and `Delete` *accepts* a soft deletion — the cleanup runs afterwards. Property
writes follow the same rule: absent fields keep their values, list types need
a `Delimiter` (one of `,` `;` `:` `|` `/`, checked at construction) and
other types must not have one — `UpsertProperty` returns a `ValidationError`
before the request, and a type change may reindex asynchronously, during which the
property reports `SourcePropertyState.Updating` (`Deleting` after a delete is
accepted).

A property id `UpsertProperty` creates must start with a lowercase letter, then lowercase letters, digits, `_` or `-`; `PropertyId` lowercases but doesn't check the first character. Creating a property with a type also reindexes, so it's `Updating` and a second `UpsertProperty` on it answers `409` until it's `Active` again. Asset uploads write only to properties that already exist, so a Media data source's properties are created here before its first upload — see [assets.md](assets.md#properties).

Use `UpsertProperties` to send several definitions for one source in one PATCH.
It returns the updated properties with their lifecycle states. A validation error rejects the whole batch.

```csharp
var properties = await client.Sources.UpsertProperties("products",
    new Dictionary<PropertyId, UpsertSourceProperty>
    {
        ["color"] = new("Color") { Type = SourcePropertyType.Text },
        ["tags"] = new("Tags") { Type = SourcePropertyType.List, Delimiter = Delimiter.From(",") },
    }, cancellationToken);
```

`DeleteProperties` starts deleting several properties in one request, like `DeleteProperty` for each. It needs at least one id: an empty list is a `ValidationError` before the request.

`Purge` removes every entry of a source and keeps the source, its properties and folders. It returns the source with `SourceStatus.Purging` until the background purge finishes; a second purge in that time is a `ConflictError`.

```csharp
await client.Sources.DeleteProperties("products", [PropertyId.From("legacy-color"), PropertyId.From("legacy-size")]);
await client.Sources.Purge("products");
```

`List` and `ListProperties` page forward the same way the applications
surface does — see [applications.md](applications.md#listing) for cursors
and the paging loop. Every `Source` carries its `SourceType` (`Generic` or `Media`); lists filter
by name substring, `SourceType`,
`SourceStatus` and inclusive created/updated windows; soft-deleted sources are
never listed.

## Folders

`ListFolders` and `GetFolder` (`/v1/sources/{sourceId}/folders[/{folderId}]`, `read:sources`) read a source's folders. A folder's `Id` is the `FolderId` an asset upload takes to put new entries in that folder — see [assets.md](assets.md#the-model).

A `SourceFolder` has `Id`, `ParentId`, `DisplayName`, `SafeName`, `Path`, `IsSystem`, `CreatedAt` and `UpdatedAt`. The root is a folder too: `IsSystem = true`, no `ParentId`.

`ListFolders` returns every folder in the source, root included, ordered by path. Pass `parentId` to get only that folder's direct children, and keep passing it when you follow `Next`. Paging works like `List` and `ListProperties` — see [applications.md](applications.md#listing) for the loop. An unknown source gives a `NotFoundError`; a known source with no matching folders gives an empty page.

`GetFolder` reads one folder. It returns a `NotFoundError` when the source or the folder doesn't exist.

```csharp
using Occtoo.Assets;

var media = SourceId.From("product-media");

await client.Sources.ListFolders(media)
    .Map(page => page.Items.Single(folder => folder.IsSystem).Id)
    .Bind(rootId => client.Sources.ListFolders(media, rootId))
    .Map(children => children.Items.Single(folder => folder.SafeName == "catalogue").Id)
    .Bind(folderId => client.Assets.Upload(media, [AssetUpload.FromFile("logo_1", "files/logo.png")], folderId));
```

`CreateFolder`, `RenameFolder`, `MoveFolder` and `DeleteFolder` (`write:sources`) change the tree. A new folder goes under a parent of the same source; its `FolderSafeName` — ASCII letters and digits only, checked at construction — becomes the last segment of its `Path` and can't change later. A move takes the folder's subfolders with it. The root folder can't be renamed, moved or deleted.

```csharp
await client.Sources.CreateFolder(media, new CreateSourceFolder(rootId, "Catalogue", FolderSafeName.From("catalogue")))
    .Bind(folder => client.Sources.MoveFolder(media, folder.Id, archiveId));
```

## Reading entries

`GetEntry` and `GetEntries` (`/v1/sources/{sourceId}/entries[/{entryId}]`,
`read:sources`) return what is stored, typed by the source's *current*
property configuration — the same `PropertyValue` union ingest writes, so a
value round-trips:

```csharp
await client.Sources.GetEntry("products", "chair-1")
    .Tap(entry =>
    {
        foreach (var property in entry.Properties)
        {
            var text = property.Value switch
            {
                PropertyValue.DecimalValue d => $"{d.Value:0.##}",
                PropertyValue.ListValue l => string.Join(", ", l.Items),
                PropertyValue.ClearValue => "(cleared)",
                var other => other.ToString(),
            };
            Console.WriteLine($"{property.Id.Value}{property.Language.Map(l => $" [{l.Value}]").GetValueOrDefault()}: {text}");
        }
    });
```

Localized properties yield one `StoredProperty` per language, all sharing
the property's `LastUpdated`. A property whose type is not configured has no
`Type` and a text value; a cleared value is `PropertyValue.Clear` (an empty
list for list types). Reads reflect *completed* ingestion, which may lag an
accepted ingest request — do not treat a not-yet-visible entry as a failed
ingest.

`GetEntries` is a bounded lookup, not a listing: 1–100 ids per call (checked
client-side), results in the requested order, missing or deleted ids simply
absent. To list a source, use [`SearchEntries`](#searching-entries). A stored value that cannot be represented as its configured type
fails the whole request: the API answers `ConflictError` when *it* cannot
convert the value, and the SDK returns `DataTypeError` when a value arrives in
a shape it cannot hold faithfully — a number beyond `decimal`'s range, a list
item that is not a string. Nothing is dropped or coerced silently.

An entry whose id is `.` or `..` can't be part of a path, so `GetEntry` returns
a `ValidationError` for it. Read it with `GetEntries`.

## Searching entries

`SearchEntries` (`/v1/sources/{sourceId}/entries/search`, `read:sources`) reads
every entry of a source, a page at a time, in entry id order. The entries look
the same as those `GetEntry` returns.

```csharp
var search = new SourceEntrySearch { Limit = 500 };   // 1 to 500, default 50
while (true)
{
    var page = await client.Sources.SearchEntries("products", search);
    if (page.IsFailure)
        return page.Error;

    foreach (var entry in page.Value.Items)
        Import(entry);

    if (!page.Value.HasMore)
        break;

    search = search with { After = page.Value.Next };
}
```

A page can be shorter than the limit, or empty, and still have more after it,
so go by `HasMore`, not by the number of items.

`Where` keeps only the entries that match. It takes the same conditions as
[card entry search](cards.md#searching-card-entries), on the source's own
properties:

```csharp
using Occtoo.Cards;

var inStock = new SourceEntrySearch
{
    Where = Where.Integer("stock").Gt(0)
        .And(Where.Text("title").InLanguages("en").Contains("chair")),
};
```

- **Localized properties:** name the language with `InLanguages`; there is no default one.
- **Property ids:** `Where.Text` and its siblings take card property ids: a lowercase letter, then letters and digits. For a source property such as `brand_name`, pass the condition as JSON: `Where.Raw("""{"text":{"property":"brand_name","eq":"Acme"}}""")`.
- **Not for sources:** segment, relation and lifecycle conditions are a `ValidationError`.
- **Freshness:** a filter sees indexed values, which can lag an ingest by a moment.

A search changes nothing, so the SDK resends it after a transient failure like
any read.
