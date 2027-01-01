using Occtoo.Cards;

namespace Occtoo.Events;

/// <summary>Any <c>selection.*</c> event.</summary>
public abstract record SelectionEvent(SelectionId SelectionId) : CloudEvent, IFilterableBySelection;

/// <summary>A selection was created.</summary>
public sealed record SelectionCreated(SelectionId SelectionId, long Revision) : SelectionEvent(SelectionId);

/// <summary>
/// A selection's name or content changed; <c>Revision</c> is higher than
/// before only when the content changed.
/// </summary>
public sealed record SelectionUpdated(SelectionId SelectionId, long Revision) : SelectionEvent(SelectionId);

/// <summary>A selection was deleted.</summary>
public sealed record SelectionDeleted(SelectionId SelectionId) : SelectionEvent(SelectionId);

/// <summary>
/// Any <c>selection_entry.*</c> event. It carries no values: read them with
/// <see cref="Selections.SelectionsClient.SearchEntries"/>. <c>Version</c> rises
/// per selection and entry; gaps are normal.
/// </summary>
public abstract record SelectionEntryEvent(
    SelectionId SelectionId,
    CardDefinitionId CardDefinitionId,
    CardId EntryId,
    long Version)
    : CloudEvent, IFilterableBySelection, IFilterableByCardDefinition;

/// <summary>An entry became part of a selection.</summary>
public sealed record SelectionEntryAdded(
    SelectionId SelectionId,
    CardDefinitionId CardDefinitionId,
    CardId EntryId,
    long Version)
    : SelectionEntryEvent(SelectionId, CardDefinitionId, EntryId, Version);

/// <summary>
/// An entry changed in something the selection reads. <c>ChangedProperties</c>
/// is empty when the change came through a related card.
/// </summary>
public sealed record SelectionEntryUpdated(
    SelectionId SelectionId,
    CardDefinitionId CardDefinitionId,
    CardId EntryId,
    long Version,
    IReadOnlyList<CardPropertyId> ChangedProperties)
    : SelectionEntryEvent(SelectionId, CardDefinitionId, EntryId, Version);

/// <summary>
/// An entry left a selection. <c>Reason</c> is <c>deleted</c>, or
/// <c>segments</c> when it no longer matches the selection's segments.
/// </summary>
public sealed record SelectionEntryRemoved(
    SelectionId SelectionId,
    CardDefinitionId CardDefinitionId,
    CardId EntryId,
    long Version,
    string Reason)
    : SelectionEntryEvent(SelectionId, CardDefinitionId, EntryId, Version);
