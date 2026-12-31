using System.Text.Json;
using System.Text.Json.Serialization;
using CSharpFunctionalExtensions;
using Occtoo.Cards;
using Occtoo.Cards.Internal;
using Occtoo.Events;
using Occtoo.Http.Internal;
using Occtoo.Sources;
using Occtoo.Sources.Internal;

namespace Occtoo.Selections.Internal;

internal sealed record SelectionSegmentsDto(IReadOnlyList<string>? Include, IReadOnlyList<string>? Exclude)
{
    internal static SelectionSegmentsDto From(IReadOnlyList<SegmentId> include, IReadOnlyList<SegmentId> exclude) =>
        new([.. include.Select(id => id.Value)], [.. exclude.Select(id => id.Value)]);
}

internal sealed record SelectionOrderDto(string By, string Direction);

internal sealed record SelectionRelatedDto(
    string RelationId,
    string? Direction,
    string? Name,
    bool Single,
    IReadOnlyList<string>? Properties,
    SelectionOrderDto? Order,
    SelectionSegmentsDto? Segments,
    IReadOnlyList<SelectionRelatedDto>? Related)
{
    internal SelectionRelated ToModel() => new(
        RelationDefinitionId.Read(RelationId),
        Enums.Read<SelectionDirection>(Direction),
        Name ?? RelationId,
        Single,
        [.. (Properties ?? []).Select(CardPropertyId.Read)],
        Order is { } order
            ? new SelectionOrder(CardPropertyId.Read(order.By), order.Direction == "Desc" ? SortDirection.Descending : SortDirection.Ascending)
            : Maybe<SelectionOrder>.None,
        [.. (Segments?.Include ?? []).Select(SegmentId.From)],
        [.. (Segments?.Exclude ?? []).Select(SegmentId.From)],
        [.. OcctooTransport.Elements(Related ?? [], "related").Select(step => step.ToModel())]);

    internal static Result<IReadOnlyList<SelectionRelatedDto>, OcctooError> From(IReadOnlyList<SelectionRelated> related)
    {
        var steps = new List<SelectionRelatedDto>(related.Count);
        foreach (var step in related)
        {
            // Left out, Occtoo would save the step as Outbound.
            if (!step.Direction.TryGetValue(out var direction))
                return new ValidationError($"Related step '{step.Name}' has no direction.");

            var nested = From(step.Related);
            if (nested.IsFailure)
                return nested.Error;

            steps.Add(new SelectionRelatedDto(
                step.RelationId.Value,
                direction.ToString(),
                step.Name,
                step.IsSingle,
                [.. step.Properties.Select(property => property.Value)],
                step.Order.Map(order => new SelectionOrderDto(order.By.Value, order.Direction == SortDirection.Descending ? "Desc" : "Asc"))
                    .GetValueOrDefault(),
                SelectionSegmentsDto.From(step.IncludeSegments, step.ExcludeSegments),
                nested.Value));
        }

        return steps;
    }
}

internal sealed record SelectionContentDto(
    string CardDefinitionId,
    IReadOnlyList<string>? Properties,
    SelectionSegmentsDto? Segments,
    IReadOnlyList<SelectionRelatedDto>? Related)
{
    internal SelectionContent ToModel() => new(
        Events.CardDefinitionId.From(CardDefinitionId),
        [.. (Properties ?? []).Select(CardPropertyId.Read)],
        [.. (Segments?.Include ?? []).Select(SegmentId.From)],
        [.. (Segments?.Exclude ?? []).Select(SegmentId.From)],
        [.. OcctooTransport.Elements(Related ?? [], "related").Select(step => step.ToModel())]);

    internal static Result<SelectionContentDto, OcctooError> From(SelectionContent content) =>
        SelectionRelatedDto.From(content.Related).Map(related => new SelectionContentDto(
            content.CardDefinitionId.Value,
            [.. content.Properties.Select(property => property.Value)],
            SelectionSegmentsDto.From(content.IncludeSegments, content.ExcludeSegments),
            related));
}

internal sealed record SelectionDto
{
    public required string Id { get; init; }

    public string Name { get; init; } = "";

    public int Revision { get; init; }

    public required SelectionContentDto Content { get; init; }

    public uint Etag { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset UpdatedAt { get; init; }

    internal Selection ToModel() => new(
        SelectionId.From(Id),
        Name,
        Revision,
        Content.ToModel(),
        ETag.From(Etag),
        CreatedAt,
        UpdatedAt);
}

internal sealed record SelectionPageDto
{
    public required SelectionDto[] Items { get; init; }

    public string? After { get; init; }

    public long? TotalCount { get; init; }
}

internal sealed record CreateSelectionDto(string Id, string Name, SelectionContentDto Content);

internal sealed record UpdateSelectionDto(string Name, SelectionContentDto Content);

internal sealed record SearchSelectionEntriesDto(
    JsonElement? Where,
    string? Language,
    IReadOnlyList<SortDto> Sort,
    int Limit,
    string? After,
    bool IncludeTotalCount)
{
    internal static SearchSelectionEntriesDto From(SelectionEntrySearch search) => new(
        search.Where.Map(WhereJson.Element).GetValueOrDefault(),
        search.Language.Map(language => language.Value).GetValueOrDefault(),
        [.. search.Sort.Select(sort => new SortDto(sort.Property.Value, sort.Direction.ToString(), sort.Mode.Map(mode => mode.ToString()).GetValueOrDefault()))],
        search.Limit,
        search.After.Map(cursor => cursor.Value).GetValueOrDefault(),
        search.IncludeTotal);
}

internal sealed record SelectionEntryPropertyDto
{
    public required string Id { get; init; }

    public JsonElement Value { get; init; }

    public IReadOnlyDictionary<string, JsonElement>? Labels { get; init; }

    public DateTimeOffset? LastUpdated { get; init; }

    // A localized property is an object of language to value; its labels are by the same languages.
    internal IEnumerable<SelectionEntryValue> ToModel() => Value.ValueKind == JsonValueKind.Object
        ? Value.EnumerateObject().Select(translation => ToModel(
            translation.Value,
            LanguageCode.Read(translation.Name),
            (Labels ?? new Dictionary<string, JsonElement>()).Where(label => label.Key == translation.Name)))
        : [ToModel(Value, Maybe<LanguageCode>.None, Labels ?? new Dictionary<string, JsonElement>())];

    private SelectionEntryValue ToModel(JsonElement value, Maybe<LanguageCode> language, IEnumerable<KeyValuePair<string, JsonElement>> labels) => new(
        CardPropertyId.Read(Id),
        StoredValues.Read(value, Maybe<SourcePropertyType>.None, Id),
        LastUpdated is { } updated ? updated : Maybe<DateTimeOffset>.None,
        language,
        [.. labels.Select(label => new SelectionEntryLabel(
            LanguageCode.Read(label.Key),
            label.Value.ValueKind == JsonValueKind.Array ? [.. label.Value.EnumerateArray().Select(Text)] : [Text(label.Value)]))]);

    private Maybe<string> Text(JsonElement label) => label.ValueKind switch
    {
        JsonValueKind.String => label.GetString()!,
        JsonValueKind.Null => Maybe<string>.None,
        _ => throw new MalformedResponseException($"Property '{Id}' has a label that is a JSON {label.ValueKind}, not a string."),
    };
}

internal sealed record SelectionEntryContentDto
{
    public required SelectionEntryPropertyDto[] Properties { get; init; }

    public required Dictionary<string, SelectionEntryDto[]> Related { get; init; }

    internal SelectionEntryContent ToModel() => new(
        [.. OcctooTransport.Elements(Properties, "properties").SelectMany(property => property.ToModel())],
        Related.ToDictionary(
            step => step.Key,
            IReadOnlyList<SelectionEntry> (step) => [.. OcctooTransport.Elements(step.Value ?? [], step.Key).Select(entry => entry.ToModel())]));
}

internal sealed record SelectionEntryDto
{
    public required string Id { get; init; }

    public required SelectionEntryContentDto Content { get; init; }

    internal SelectionEntry ToModel() => new(CardId.From(Id), Content.ToModel());
}

internal sealed record SelectionEntriesDto
{
    public int Revision { get; init; }

    public int? TrackedRevision { get; init; }

    public required SelectionEntryDto[] Items { get; init; }

    public string? After { get; init; }

    public long? TotalCount { get; init; }

    internal SelectionEntriesResult ToModel() => new(
        Pages.ToPage(Items, After, TotalCount, entry => entry.ToModel()),
        Revision,
        TrackedRevision is { } tracked ? tracked : Maybe<int>.None);
}

[JsonSourceGenerationOptions(
    JsonSerializerDefaults.Web,
    RespectNullableAnnotations = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(SelectionDto))]
[JsonSerializable(typeof(SelectionPageDto))]
[JsonSerializable(typeof(CreateSelectionDto))]
[JsonSerializable(typeof(UpdateSelectionDto))]
[JsonSerializable(typeof(SearchSelectionEntriesDto))]
[JsonSerializable(typeof(SelectionEntriesDto))]
internal sealed partial class SelectionsJsonContext : JsonSerializerContext;
