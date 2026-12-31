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
/// A managed tag linked by key gives its key; its text is in <c>Labels</c>,
/// which is empty for any other value.
/// </summary>
public sealed record SelectionEntryValue(
    CardPropertyId Id,
    PropertyValue Value,
    Maybe<DateTimeOffset> LastUpdated,
    Maybe<LanguageCode> Language,
    IReadOnlyList<SelectionEntryLabel> Labels);

/// <summary>
/// The text of the managed tags in a value, in one language. <c>Texts</c> has
/// one item per tag, in the order of the value, absent where a tag has no text
/// in the language. <c>Language</c> is absent when a tag has one text for
/// every language.
/// </summary>
public sealed record SelectionEntryLabel(Maybe<LanguageCode> Language, IReadOnlyList<Maybe<string>> Texts);

/// <summary>
/// What a selection reads of an entry: its values, and the related entries of
/// each related step under the step's name.
/// </summary>
public sealed record SelectionEntryContent(
    IReadOnlyList<SelectionEntryValue> Values,
    IReadOnlyDictionary<string, IReadOnlyList<SelectionEntry>> Related);

/// <summary>An entry read with a selection.</summary>
public sealed record SelectionEntry(CardId Id, SelectionEntryContent Content);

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

/// <summary>
/// A search in the entries of a selection: which entries and in which order.
/// Filter and sort on <c>id</c> or the properties the selection reads of its
/// main card. Up to 16 sort keys.
/// </summary>
public sealed record SelectionEntrySearch
{
    private SelectionEntrySearch()
    {
    }

    internal Maybe<Where> Where { get; private init; }

    internal Maybe<LanguageCode> Language { get; private init; }

    internal IReadOnlyList<(CardPropertyId Property, SortDirection Direction, Maybe<ListSortMode> Mode)> Sort { get; private init; } = [];

    internal int Limit { get; private init; } = 50;

    internal Maybe<PageCursor> After { get; private init; }

    internal bool IncludeTotal { get; private init; }

    /// <summary>Every entry; localized properties are sorted in <paramref name="language"/>.</summary>
    public static SelectionEntrySearch All(Maybe<LanguageCode> language = default) => new() { Language = language };

    /// <summary>
    /// The entries the condition matches; localized properties are matched and
    /// sorted in <paramref name="language"/>. Segment, relation and lifecycle
    /// conditions are a <see cref="ValidationError"/>.
    /// </summary>
    public static SelectionEntrySearch Matching(Where where, Maybe<LanguageCode> language = default) =>
        new() { Where = where ?? throw new ArgumentNullException(nameof(where)), Language = language };

    /// <summary>Adds a sort key; a list property compares its lowest or highest value by <paramref name="mode"/>.</summary>
    public SelectionEntrySearch OrderBy(
        CardPropertyId property, SortDirection direction = SortDirection.Ascending, Maybe<ListSortMode> mode = default) =>
        this with { Sort = [.. Sort, (property, direction, mode)] };

    /// <summary>Counts every matching entry into <see cref="Page{T}.Total"/>.</summary>
    public SelectionEntrySearch WithTotal() => this with { IncludeTotal = true };

    /// <summary>How many entries a page holds: 1 to <see cref="SelectionsClient.MaxEntriesPerRead"/>, 50 when left out.</summary>
    public SelectionEntrySearch Take(int limit) =>
        this with
        {
            Limit = limit is >= 1 and <= SelectionsClient.MaxEntriesPerRead
                ? limit
                : throw new ArgumentOutOfRangeException(nameof(limit), $"A page holds 1 to {SelectionsClient.MaxEntriesPerRead} entries."),
        };

    /// <summary>Continues after a page's <see cref="Page{T}.Next"/>; keep everything else the same.</summary>
    public SelectionEntrySearch ContinueAfter(PageCursor cursor) => this with { After = cursor };
}
