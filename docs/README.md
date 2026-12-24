# Documentation

Documentation for people working *on* the SDK. Documentation for people *using*
Occtoo lives at [docs.occtoo.com](https://docs.occtoo.com).

| Document | Contents |
|---|---|
| [authentication.md](authentication.md) | Every way to authenticate, which to choose, and what the SDK handles for you |
| [applications.md](applications.md) | Managing the tenant's applications and their grants — the identities behind client credentials |
| [cards.md](cards.md) | Card identifiers and the `Where` condition language shared by segments, exports and card search |
| [destinations.md](destinations.md) | Destinations as Studio creates them, their versions, endpoints and publishes |
| [selections.md](selections.md) | Selections: managing them, reading their entries, and following their events |
| [managed-tags.md](managed-tags.md) | Managed tags and their plain or localized values |
| [languages.md](languages.md) | The tenant's languages, its default language, and how stored codes read back |
| [sources.md](sources.md) | Typed ingest: the entry model, value objects, and the receipt | plus source and property management
| [events.md](events.md) | Typed events: pattern matching, the filter builder, cursors, the SSE stream, and durable-consumer batches |
| [assets.md](assets.md) | Asset uploads: the upload, properties, replacing a file, the steps underneath, and progress |
| [image-conversions.md](image-conversions.md) | Image conversions: queuing a conversion and reading its job, uploading an original once, the conversion parameters, conversion presets, link lifetimes, and failures |
| [errors.md](errors.md) | The `Result`/`OcctooError` model and how to branch on it |
| [observability.md](observability.md) | Logging categories and levels, and OpenTelemetry tracing |
| [conventions.md](conventions.md) | How the repository is organised and why — layout, targets, packaging, CI, dependency policy |
| [design-principles.md](design-principles.md) | What "good developer experience" means here, and the open design decisions |
| [releasing.md](releasing.md) | How a version is decided, tagged, released and published |

As the remaining feature surfaces land, their guides belong here too, each with
a runnable counterpart under [`../examples/`](../examples).
