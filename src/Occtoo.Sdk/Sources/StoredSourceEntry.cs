using CSharpFunctionalExtensions;
using Occtoo.Cards;

namespace Occtoo.Sources;

/// <summary>
/// A source entry as persisted, with values typed by the source's current
/// property configuration. Reads reflect completed ingestion, which may lag
/// an accepted ingest request.
/// </summary>
public sealed record StoredSourceEntry(
    EntryId Id,
    IReadOnlyList<StoredProperty> Properties,
    DateTimeOffset LastUpdated);

/// <summary>
/// One stored value of an entry property. Localized properties yield one
/// item per language, all sharing the property's <c>LastUpdated</c>. A
/// property whose type is not configured has no <c>Type</c> and a text
/// value; a cleared value is <see cref="PropertyValue.Clear"/> (an empty
/// list for list types).
/// </summary>
public sealed record StoredProperty(
    PropertyId Id,
    PropertyValue Value,
    Maybe<SourcePropertyType> Type,
    Maybe<Delimiter> Delimiter,
    DateTimeOffset LastUpdated,
    Maybe<LanguageCode> Language);

/// <summary>Which entries of a source to read, where to start and how many.</summary>
public sealed record SourceEntrySearch
{
    /// <summary>
    /// The entries to keep, by the source's own properties; absent keeps every
    /// entry. A localized property needs <c>InLanguages</c>. Segments,
    /// relations and lifecycles are card conditions, which a source refuses.
    /// Pass a property id that is not a valid <see cref="CardPropertyId"/>
    /// through <see cref="Cards.Where.Raw"/>.
    /// </summary>
    public Maybe<Where> Where { get; init; } = Maybe<Where>.None;

    /// <summary>The position to continue from, with the same <see cref="Where"/>; absent starts at the beginning.</summary>
    public Maybe<PageCursor> After { get; init; } = Maybe<PageCursor>.None;

    /// <summary>Maximum entries per page, 1 to <see cref="SourcesClient.MaxEntriesPerPage"/>. Defaults to 50.</summary>
    public int Limit { get; init; } = 50;
}
