using CSharpFunctionalExtensions;
using Occtoo.Cards;
using Occtoo.Events;

namespace Occtoo.Selections;

/// <summary>Which way a related step follows its relation definition.</summary>
public enum SelectionDirection
{
    /// <summary>From the relation definition's source card definition to its target.</summary>
    Outbound,

    /// <summary>From the relation definition's target card definition back to its source.</summary>
    Inbound,
}

/// <summary>The order of related cards: a property of the related card, or <c>id</c>.</summary>
public sealed record SelectionOrder(CardPropertyId By, SortDirection Direction);

/// <summary>
/// What a selection reads: cards of one card definition, the card properties
/// picked, optionally narrowed to segments, with related cards nested. Up to
/// 1000 card properties and 100 related steps in all, 6 levels deep. Build it
/// with <see cref="Of"/>.
/// </summary>
public sealed record SelectionContent(
    CardDefinitionId CardDefinitionId,
    IReadOnlyList<CardPropertyId> Properties,
    IReadOnlyList<SegmentId> IncludeSegments,
    IReadOnlyList<SegmentId> ExcludeSegments,
    IReadOnlyList<SelectionRelated> Related)
{
    /// <summary>Content of the cards of a card definition.</summary>
    public static SelectionContent Of(CardDefinitionId cardDefinitionId) => new(cardDefinitionId, [], [], [], []);

    /// <summary>Reads these card properties. The card id is always read, so leave <c>id</c> out.</summary>
    public SelectionContent Select(params IReadOnlyList<CardPropertyId> properties) =>
        this with { Properties = [.. Properties, .. properties] };

    /// <summary>Only cards in at least one of these segments of the card definition.</summary>
    public SelectionContent InSegments(params IReadOnlyList<SegmentId> segments) =>
        this with { IncludeSegments = [.. IncludeSegments, .. segments] };

    /// <summary>No cards in any of these segments of the card definition.</summary>
    public SelectionContent NotInSegments(params IReadOnlyList<SegmentId> segments) =>
        this with { ExcludeSegments = [.. ExcludeSegments, .. segments] };

    /// <summary>Reads related cards with each card.</summary>
    public SelectionContent WithRelated(params IReadOnlyList<SelectionRelated> related) =>
        this with { Related = [.. Related, .. related] };
}

/// <summary>
/// The cards related to a card through one relation definition, read under
/// <c>Name</c>. Build it with <see cref="Outbound"/> or <see cref="Inbound"/>.
/// </summary>
public sealed record SelectionRelated(
    RelationDefinitionId RelationId,
    Maybe<SelectionDirection> Direction,
    string Name,
    bool IsSingle,
    IReadOnlyList<CardPropertyId> Properties,
    Maybe<SelectionOrder> Order,
    IReadOnlyList<SegmentId> IncludeSegments,
    IReadOnlyList<SegmentId> ExcludeSegments,
    IReadOnlyList<SelectionRelated> Related)
{
    /// <summary>The target cards of a relation definition, related to its source cards.</summary>
    public static SelectionRelated Outbound(RelationDefinitionId relationId) => Along(relationId, SelectionDirection.Outbound);

    /// <summary>The source cards of a relation definition, related to its target cards.</summary>
    public static SelectionRelated Inbound(RelationDefinitionId relationId) => Along(relationId, SelectionDirection.Inbound);

    /// <summary>
    /// The name the related cards are read under; the relation definition's id
    /// otherwise. It can't repeat among the steps of one card or match one of
    /// its properties.
    /// </summary>
    public SelectionRelated Named(string name) =>
        this with { Name = string.IsNullOrWhiteSpace(name) ? throw new ArgumentException("A name must not be empty.", nameof(name)) : name };

    /// <summary>Only the first related card.</summary>
    public SelectionRelated OnlyFirst() => this with { IsSingle = true };

    /// <summary>Reads these card properties of the related cards. The card id is always read, so leave <c>id</c> out.</summary>
    public SelectionRelated Select(params IReadOnlyList<CardPropertyId> properties) =>
        this with { Properties = [.. Properties, .. properties] };

    /// <summary>Orders the related cards by one of their properties; the relation definition's own order otherwise.</summary>
    public SelectionRelated OrderedBy(CardPropertyId property, SortDirection direction = SortDirection.Ascending) =>
        this with { Order = new SelectionOrder(property, direction) };

    /// <summary>Only related cards in at least one of these segments of their card definition.</summary>
    public SelectionRelated InSegments(params IReadOnlyList<SegmentId> segments) =>
        this with { IncludeSegments = [.. IncludeSegments, .. segments] };

    /// <summary>No related cards in any of these segments of their card definition.</summary>
    public SelectionRelated NotInSegments(params IReadOnlyList<SegmentId> segments) =>
        this with { ExcludeSegments = [.. ExcludeSegments, .. segments] };

    /// <summary>Reads cards related to the related cards.</summary>
    public SelectionRelated WithRelated(params IReadOnlyList<SelectionRelated> related) =>
        this with { Related = [.. Related, .. related] };

    private static SelectionRelated Along(RelationDefinitionId relationId, SelectionDirection direction) =>
        new(relationId, direction, relationId.Value, false, [], Maybe<SelectionOrder>.None, [], [], []);
}
