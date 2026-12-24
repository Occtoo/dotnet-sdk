using CSharpFunctionalExtensions;
using Occtoo.Events;
using Occtoo.Http.Internal;
using Occtoo.Selections.Internal;

namespace Occtoo.Selections;

/// <summary>
/// The tenant's selections and the entries in them. Reached through
/// <see cref="OcctooClient.Selections"/>. Reads require
/// <see cref="Authentication.OcctooScopes.ReadDestinations"/>, writes
/// <see cref="Authentication.OcctooScopes.WriteDestinations"/>.
/// </summary>
/// <remarks>
/// A response with entries over 8 MiB is refused: take fewer entries. A
/// credential that an access policy restricts can't read entries, which is a
/// <see cref="ForbiddenError"/>.
/// </remarks>
public sealed class SelectionsClient
{
    /// <summary>The most entries one <see cref="ListEntries"/> or <see cref="GetEntries"/> call may read.</summary>
    public const int MaxEntriesPerRead = 500;

    private const string Route = "v1/selections";

    private readonly HttpClient _httpClient;
    private readonly TimeSpan _requestTimeout;

    internal SelectionsClient(HttpClient httpClient, TimeSpan requestTimeout)
    {
        _httpClient = httpClient;
        _requestTimeout = requestTimeout;
    }

    /// <summary>Reads one page of selections, ordered by id.</summary>
    public Task<Result<Page<Selection>, OcctooError>> List(
        SelectionListQuery? query = null,
        CancellationToken cancellationToken = default)
    {
        query ??= new SelectionListQuery();
        var uri = new QueryString(Route)
            .Add("name", query.Name)
            .Add("createdFrom", query.CreatedFrom)
            .Add("createdTo", query.CreatedTo)
            .Add("updatedFrom", query.UpdatedFrom)
            .Add("updatedTo", query.UpdatedTo)
            .Add(query.Page)
            .ToUri();

        return Pages.Validate(query.Page)
            .Bind(() => OcctooTransport.Send(_httpClient, _requestTimeout, OcctooTransport.Request(HttpMethod.Get, uri),
                "list selections", SelectionsJsonContext.Default.SelectionPageDto, cancellationToken,
                [new("occtoo.page.limit", query.Page.Limit)]))
            .MapResponse(page => Pages.ToPage(page.Items, page.After, page.TotalCount, dto => dto.ToModel()));
    }

    /// <summary>Reads a selection.</summary>
    public Task<Result<Selection, OcctooError>> Get(SelectionId selectionId, CancellationToken cancellationToken = default) =>
        Send(OcctooTransport.Request(HttpMethod.Get, SelectionUri(selectionId)), "get selection", selectionId, cancellationToken);

    /// <summary>
    /// Creates a selection. An id already taken is a <see cref="ConflictError"/>;
    /// an unknown card definition, card property, relation definition or
    /// segment is a <see cref="ValidationError"/>.
    /// </summary>
    public Task<Result<Selection, OcctooError>> Create(CreateSelection selection, CancellationToken cancellationToken = default) =>
        selection?.Content is null
            ? Task.FromResult(Result.Failure<Selection, OcctooError>(new ValidationError("A selection with content is required.")))
            : SelectionContentDto.From(selection.Content)
                .Bind(content => Send(
                    OcctooTransport.Request(HttpMethod.Post, new Uri(Route, UriKind.Relative),
                        new CreateSelectionDto(selection.Id.Value, selection.Name.Value, content),
                        SelectionsJsonContext.Default.CreateSelectionDto),
                    "create selection", selection.Id, cancellationToken));

    /// <summary>
    /// Replaces a selection's name and whole content. A stale
    /// <see cref="UpdateSelection.ETag"/> is a <see cref="ConflictError"/>.
    /// </summary>
    public Task<Result<Selection, OcctooError>> Update(
        SelectionId selectionId,
        UpdateSelection selection,
        CancellationToken cancellationToken = default) =>
        selection?.Content is null
            ? Task.FromResult(Result.Failure<Selection, OcctooError>(new ValidationError("A selection with content is required.")))
            : SelectionContentDto.From(selection.Content)
                .Bind(content => Send(
                    IfMatch(selection.ETag, OcctooTransport.Request(HttpMethod.Put, SelectionUri(selectionId),
                        new UpdateSelectionDto(selection.Name.Value, content),
                        SelectionsJsonContext.Default.UpdateSelectionDto)),
                    "update selection", selectionId, cancellationToken));

    /// <summary>
    /// Deletes a selection for good; succeeds when it is already gone. With
    /// <paramref name="etag"/>, a change made since is a <see cref="ConflictError"/>.
    /// </summary>
    public Task<UnitResult<OcctooError>> Delete(
        SelectionId selectionId,
        Maybe<ETag> etag = default,
        CancellationToken cancellationToken = default) =>
        OcctooTransport.Send(_httpClient, _requestTimeout, IfMatch(etag, OcctooTransport.Request(HttpMethod.Delete, SelectionUri(selectionId))),
            "delete selection", cancellationToken, [Tag(selectionId)]);

    // ── Entries ────────────────────────────────────────────────────────────

    /// <summary>
    /// Reads one page of the entries in a selection, in entry id order. A page
    /// can be shorter than the limit, or empty, and still have more after it:
    /// follow <see cref="Page{T}.Next"/> until it is absent.
    /// </summary>
    public Task<Result<SelectionEntriesResult, OcctooError>> ListEntries(
        SelectionId selectionId,
        SelectionEntryListQuery? query = null,
        CancellationToken cancellationToken = default)
    {
        query ??= new SelectionEntryListQuery();
        if (query.Limit is < 1 or > MaxEntriesPerRead)
        {
            return Task.FromResult(Result.Failure<SelectionEntriesResult, OcctooError>(
                new ValidationError($"Limit must be between 1 and {MaxEntriesPerRead}.")));
        }

        var uri = new QueryString($"{SelectionUri(selectionId)}/entries").Add("after", query.After).Add("limit", query.Limit).ToUri();
        return SendEntries(OcctooTransport.Request(HttpMethod.Get, uri), "list selection entries",
            [Tag(selectionId), new("occtoo.page.limit", query.Limit)], cancellationToken);
    }

    /// <summary>
    /// Reads up to <see cref="MaxEntriesPerRead"/> entries by id: one item per
    /// id, in the requested order. An entry that is not in the selection comes
    /// back without <see cref="SelectionEntry.Content"/>.
    /// </summary>
    public Task<Result<SelectionEntriesResult, OcctooError>> GetEntries(
        SelectionId selectionId,
        IReadOnlyList<CardId> entryIds,
        CancellationToken cancellationToken = default)
    {
        if (entryIds is null or { Count: 0 })
        {
            return Task.FromResult(Result.Failure<SelectionEntriesResult, OcctooError>(
                new ValidationError("At least one entry id is required.")));
        }

        if (entryIds.Count > MaxEntriesPerRead)
        {
            return Task.FromResult(Result.Failure<SelectionEntriesResult, OcctooError>(
                new ValidationError($"At most {MaxEntriesPerRead} entry ids can be read per request.")));
        }

        var request = OcctooTransport.Request(HttpMethod.Post, new Uri($"{SelectionUri(selectionId)}/entries/read", UriKind.Relative),
            new ReadSelectionEntriesDto([.. entryIds.Select(id => id.Value)]), SelectionsJsonContext.Default.ReadSelectionEntriesDto);

        // A read changes nothing, so it is safe to resend after a transient failure.
        request.Options.Set(OcctooResilience.Replayable, true);

        return SendEntries(request, "get selection entries",
            [Tag(selectionId), new("occtoo.entry.count", entryIds.Count)], cancellationToken);
    }

    private Task<Result<Selection, OcctooError>> Send(
        HttpRequestMessage request, string operation, SelectionId selectionId, CancellationToken cancellationToken) =>
        OcctooTransport.Send(_httpClient, _requestTimeout, request, operation,
                SelectionsJsonContext.Default.SelectionDto, cancellationToken, [Tag(selectionId)])
            .MapResponse(dto => dto.ToModel());

    private Task<Result<SelectionEntriesResult, OcctooError>> SendEntries(
        HttpRequestMessage request, string operation, IReadOnlyList<KeyValuePair<string, object?>> tags, CancellationToken cancellationToken) =>
        OcctooTransport.Send(_httpClient, _requestTimeout, request, operation,
                SelectionsJsonContext.Default.SelectionEntriesDto, cancellationToken, tags)
            .MapResponse(dto => dto.ToModel());

    private static HttpRequestMessage IfMatch(Maybe<ETag> etag, HttpRequestMessage request) =>
        etag.HasValue ? etag.Value.AddTo(request) : request;

    private static Uri SelectionUri(SelectionId selectionId) =>
        new($"{Route}/{Uri.EscapeDataString(selectionId.Value)}", UriKind.Relative);

    private static KeyValuePair<string, object?> Tag(SelectionId selectionId) => new("occtoo.selection.id", selectionId.Value);
}
