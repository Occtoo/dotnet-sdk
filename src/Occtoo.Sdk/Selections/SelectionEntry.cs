using CSharpFunctionalExtensions;
using Occtoo.Cards;
using Occtoo.Events;
using Occtoo.Sources;

namespace Occtoo.Selections;

/// <summary>
/// One value of a selection entry. A localized property yields one value per
/// language; a property without a value is <see cref="PropertyValue.Clear"/>.
/// Occtoo sends no property type here, so every number is a
/// <see cref="PropertyValue.DecimalValue"/> and a timestamp is ISO 8601 text.
/// </summary>
public sealed record SelectionEntryValue(
    CardPropertyId Id,
    PropertyValue Value,
    Maybe<DateTimeOffset> LastUpdated,
    Maybe<LanguageCode> Language);

/// <summary>
/// What a selection reads of an entry: its values, and the related entries of
/// each related step under the step's name.
/// </summary>
public sealed record SelectionEntryContent(
    IReadOnlyList<SelectionEntryValue> Values,
    IReadOnlyDictionary<string, IReadOnlyList<SelectionEntry>> Related);

/// <summary>
/// An entry read with a selection. <c>Content</c> is absent only in a read by
/// id, for an entry that is not in the selection.
/// </summary>
public sealed record SelectionEntry(CardId Id, Maybe<SelectionEntryContent> Content);

/// <summary>
/// Entries read with a selection, and the <c>Revision</c> they were read with.
/// <c>TrackedRevision</c> is the revision changes are tracked for, absent
/// until tracking has started: once it equals <c>Revision</c>, every later
/// change gives a <see cref="SelectionEntryEvent"/>.
/// </summary>
public sealed record SelectionEntriesResult(Page<SelectionEntry> Entries, int Revision, Maybe<int> TrackedRevision);

/// <summary>Where to read a selection's entries and how much.</summary>
public sealed record SelectionEntryListQuery
{
    /// <summary>The position to continue from; absent starts at the beginning.</summary>
    public Maybe<PageCursor> After { get; init; } = Maybe<PageCursor>.None;

    /// <summary>Maximum entries per page, 1 to <see cref="SelectionsClient.MaxEntriesPerRead"/>. Defaults to 50.</summary>
    public int Limit { get; init; } = 50;
}
