using CSharpFunctionalExtensions;
using Microsoft.Extensions.Logging;
using Occtoo.Assets;
using Occtoo.Cards.Internal;
using Occtoo.Http.Internal;
using Occtoo.Logging;
using Occtoo.Sources.Internal;

namespace Occtoo.Sources;

/// <summary>
/// The typed ingest surface — <c>POST /v1/sources/{sourceId}</c>. Reached through
/// <see cref="OcctooClient.Sources"/>.
/// </summary>
/// <remarks>
/// Requires a tenant-level application credential with the
/// <see cref="Authentication.OcctooScopes.WriteSources"/> scope and access to
/// the target source.
/// </remarks>
public sealed class SourcesClient
{
    /// <summary>
    /// Occtoo's recommended ceiling for entries in a single request. Larger
    /// batches are not rejected by the SDK, but splitting them keeps ingestion
    /// performing well.
    /// </summary>
    public const int RecommendedMaxEntriesPerRequest = 1000;

    private readonly HttpClient _httpClient;
    private readonly ILogger _logger;
    private readonly TimeSpan _requestTimeout;

    internal SourcesClient(HttpClient httpClient, ILogger logger, TimeSpan requestTimeout)
    {
        _httpClient = httpClient;
        _logger = logger;
        _requestTimeout = requestTimeout;
    }

    /// <summary>
    /// Upserts typed entries into a source. Validation is all-or-nothing: either
    /// every entry is accepted and queued, or none are.
    /// </summary>
    /// <param name="sourceId">The source to ingest into.</param>
    /// <param name="entries">The entries to upsert. At least one.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>
    /// The receipt for the accepted batch, or the <see cref="OcctooError"/>
    /// explaining the rejection — retry <see cref="TransientError"/> failures
    /// with backoff, honoring <see cref="RateLimitError.RetryAfter"/>; never
    /// retry an accepted batch.
    /// </returns>
    /// <example>
    /// <code>
    /// await client.Sources
    ///     .IngestEntries(
    ///         SourceId.From("products"),
    ///         [
    ///             SourceEntry.WithId("sku-123")
    ///                 .WithLocalizedText("name", "Blue chair", "en")
    ///                 .WithDecimal("price", 100.111m)
    ///                 .WithList("tags", "summer", "sale"),
    ///         ])
    ///     .Tap(receipt => logger.LogInformation("accepted {Id}", receipt.CorrelationId.Value))
    ///     .TapError(error => logger.LogWarning("rejected: {Error}", error));
    /// </code>
    /// </example>
    public Task<Result<IngestReceipt, OcctooError>> IngestEntries(
        SourceId sourceId,
        IReadOnlyCollection<SourceEntry> entries,
        CancellationToken cancellationToken = default)
    {
        // Even argument mistakes are results, not exceptions — the nullable
        // annotations already warn at compile time; at runtime they stay on
        // the failure track like every other rejected input.
        if (entries is null or { Count: 0 })
            return Task.FromResult(Result.Failure<IngestReceipt, OcctooError>(new ValidationError("At least one entry is required.")));

        // A deletion that gained properties through `with` is the API's 400, caught here.
        var invalidDeletions = entries
            .Select((entry, index) => (entry, index))
            .Where(item => item.entry.IsDeletion && item.entry.Properties.Count > 0)
            .ToDictionary(
                item => $"entries[{item.index}].properties",
                IReadOnlyList<string> (_) => ["Deleted entries cannot carry properties."]);
        if (invalidDeletions.Count > 0)
            return Task.FromResult(Result.Failure<IngestReceipt, OcctooError>(
                new ValidationError("Deleted entries cannot carry properties.", invalidDeletions)));

        OcctooLog.Ingesting(_logger, entries.Count, sourceId.Value);

        var request = OcctooTransport.Request(
            HttpMethod.Post, SourceUri(sourceId), new IngestRequestBody(entries), IngestJsonContext.Default.IngestRequestBody);

        // Entries are upserts: resending an already-accepted batch is harmless.
        request.Options.Set(OcctooResilience.Replayable, true);

        return OcctooTransport.Send(_httpClient, _requestTimeout, request, $"ingest {sourceId.Value}",
                IngestJsonContext.Default.TypedIngestAcceptedDto, cancellationToken,
                [new("occtoo.source.id", sourceId.Value), new("occtoo.ingest.entry_count", entries.Count)],
                accepted => [new("occtoo.ingest.correlation_id", accepted.CorrelationId)])
            .MapResponse(ToReceipt)
            .Tap(receipt => OcctooLog.IngestAccepted(
                _logger, receipt.AcceptedEntryCount, receipt.SourceId.Value, receipt.CorrelationId.Value))
            .TapError(error => OcctooLog.IngestFailed(_logger, sourceId.Value, error));
    }

    // ── Source management ──────────────────────────────────────────────────
    // Reads need read:sources, writes need write:sources; an application
    // credential also needs a grant for the source (or `sources` for all).

    /// <summary>Reads one page of the tenant's sources. Soft-deleted sources are never listed.</summary>
    public Task<Result<Page<Source>, OcctooError>> List(
        SourceListQuery? query = null,
        CancellationToken cancellationToken = default)
    {
        query ??= new SourceListQuery();
        var uri = new QueryString("v1/sources")
            .Add("name", query.Name)
            .AddEnum("type", query.Type)
            .AddEnum("status", query.Status)
            .Add("createdFrom", query.CreatedFrom)
            .Add("createdTo", query.CreatedTo)
            .Add("updatedFrom", query.UpdatedFrom)
            .Add("updatedTo", query.UpdatedTo)
            .Add(query.Page)
            .ToUri();

        return Pages.Validate(query.Page)
            .Bind(() => OcctooTransport.Send(_httpClient, _requestTimeout, OcctooTransport.Request(HttpMethod.Get, uri), "list sources",
                SourcesJsonContext.Default.ForwardPageDtoSourceDto, cancellationToken,
                [new("occtoo.page.limit", query.Page.Limit)]))
            .MapResponse(page => Pages.ToPage(page.Items, page.After, page.TotalCount, dto => dto.ToModel()));
    }

    /// <summary>Reads one source's metadata.</summary>
    public Task<Result<Source, OcctooError>> Get(
        SourceId sourceId,
        CancellationToken cancellationToken = default) =>
        OcctooTransport.Send(_httpClient, _requestTimeout, OcctooTransport.Request(HttpMethod.Get, SourceUri(sourceId)),
                "get source", SourcesJsonContext.Default.SourceDto, cancellationToken, SourceTag(sourceId))
            .MapResponse(dto => dto.ToModel());

    /// <summary>
    /// Creates a source, generic unless <see cref="CreateSource.Type"/> says
    /// otherwise. Requires a grant for all sources (<c>sources</c>), not just
    /// the new id.
    /// </summary>
    public Task<Result<Source, OcctooError>> Create(
        CreateSource source,
        CancellationToken cancellationToken = default)
    {
        if (source is null)
            return Task.FromResult(Result.Failure<Source, OcctooError>(new ValidationError("A source is required.")));

        if (string.IsNullOrWhiteSpace(source.Name))
            return Task.FromResult(Result.Failure<Source, OcctooError>(new ValidationError("A source name is required.")));

        var body = new CreateSourceDto(
            source.Id.Value,
            source.Name,
            source.Description.GetValueOrDefault(),
            source.Type);
        return OcctooTransport.Send(_httpClient, _requestTimeout,
                OcctooTransport.Request(HttpMethod.Post, new Uri("v1/sources", UriKind.Relative), body,
                    SourcesJsonContext.Default.CreateSourceDto),
                "create source", SourcesJsonContext.Default.SourceDto, cancellationToken)
            .MapResponse(dto => dto.ToModel());
    }

    /// <summary>Changes a source's name and/or description.</summary>
    public Task<Result<Source, OcctooError>> Update(
        SourceId sourceId,
        UpdateSource changes,
        CancellationToken cancellationToken = default)
    {
        if (changes is null)
            return Task.FromResult(Result.Failure<Source, OcctooError>(new ValidationError("Changes are required.")));

        var body = new UpdateSourceDto(changes.Name.GetValueOrDefault(), changes.Description.GetValueOrDefault());
        return OcctooTransport.Send(_httpClient, _requestTimeout,
                OcctooTransport.Request(HttpMethod.Patch, SourceUri(sourceId), body, SourcesJsonContext.Default.UpdateSourceDto),
                "update source", SourcesJsonContext.Default.SourceDto, cancellationToken, SourceTag(sourceId))
            .MapResponse(dto => dto.ToModel());
    }

    /// <summary>
    /// Soft-deletes a source and starts its cleanup workflow. Success means
    /// the deletion was accepted, not completed.
    /// </summary>
    public Task<UnitResult<OcctooError>> Delete(
        SourceId sourceId,
        CancellationToken cancellationToken = default) =>
        OcctooTransport.Send(_httpClient, _requestTimeout, OcctooTransport.Request(HttpMethod.Delete, SourceUri(sourceId)), "delete source", cancellationToken, SourceTag(sourceId));

    /// <summary>
    /// Starts removing every entry of a source; the source, its properties and
    /// folders stay. The returned source reports <see cref="SourceStatus.Purging"/>
    /// until the purge finishes, and a second purge meanwhile is a
    /// <see cref="ConflictError"/>.
    /// </summary>
    public Task<Result<Source, OcctooError>> Purge(
        SourceId sourceId,
        CancellationToken cancellationToken = default) =>
        OcctooTransport.Send(_httpClient, _requestTimeout,
                OcctooTransport.Request(HttpMethod.Post, new Uri($"{SourceUri(sourceId)}/purge", UriKind.Relative)),
                "purge source", SourcesJsonContext.Default.SourceDto, cancellationToken, SourceTag(sourceId))
            .MapResponse(dto => dto.ToModel());

    /// <summary>Reads one page of a source's properties.</summary>
    public Task<Result<Page<SourceProperty>, OcctooError>> ListProperties(
        SourceId sourceId,
        PageRequest? page = null,
        CancellationToken cancellationToken = default)
    {
        page ??= new PageRequest();
        var uri = new QueryString($"v1/sources/{Uri.EscapeDataString(sourceId.Value)}/properties")
            .Add(page)
            .ToUri();

        return Pages.Validate(page)
            .Bind(() => OcctooTransport.Send(_httpClient, _requestTimeout, OcctooTransport.Request(HttpMethod.Get, uri), "list source properties",
                SourcesJsonContext.Default.ForwardPageDtoSourcePropertyDto, cancellationToken,
                [new("occtoo.source.id", sourceId.Value), new("occtoo.page.limit", page.Limit)]))
            .MapResponse(result => Pages.ToPage(result.Items, result.After, result.TotalCount, dto => dto.ToModel()));
    }

    /// <summary>Reads one property's metadata and workflow state.</summary>
    public Task<Result<SourceProperty, OcctooError>> GetProperty(
        SourceId sourceId,
        PropertyId propertyId,
        CancellationToken cancellationToken = default) =>
        OcctooTransport.Send(_httpClient, _requestTimeout, OcctooTransport.Request(HttpMethod.Get, PropertyUri(sourceId, propertyId)),
                "get source property", SourcesJsonContext.Default.SourcePropertyDto, cancellationToken, PropertyTag(sourceId, propertyId))
            .MapResponse(dto => dto.ToModel());

    /// <summary>Creates or updates a property's metadata.</summary>
    public Task<Result<SourceProperty, OcctooError>> UpsertProperty(
        SourceId sourceId,
        PropertyId propertyId,
        UpsertSourceProperty property,
        CancellationToken cancellationToken = default) =>
        UpsertSourcePropertyDto.From(property)
            .Bind(body => OcctooTransport.Send(_httpClient, _requestTimeout,
                OcctooTransport.Request(HttpMethod.Put, PropertyUri(sourceId, propertyId), body,
                    SourcesJsonContext.Default.UpsertSourcePropertyDto),
                "upsert source property", SourcesJsonContext.Default.SourcePropertyDto, cancellationToken, PropertyTag(sourceId, propertyId)))
            .MapResponse(dto => dto.ToModel());

    /// <summary>Creates or updates several properties of one source in a single PATCH request.</summary>
    /// <param name="sourceId">The source whose property definitions to change.</param>
    /// <param name="properties">One or more property definitions keyed by property ID. Omitted properties keep their existing definitions.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The properties returned by the API, including their lifecycle states.</returns>
    public async Task<Result<IReadOnlyList<SourceProperty>, OcctooError>> UpsertProperties(
        SourceId sourceId,
        IReadOnlyDictionary<PropertyId, UpsertSourceProperty> properties,
        CancellationToken cancellationToken = default)
    {
        if (properties is null or { Count: 0 })
            return new ValidationError("At least one property is required.");

        var items = new List<UpsertSourcePropertyDto>(properties.Count);
        foreach (var (id, property) in properties)
        {
            var item = UpsertSourcePropertyDto.From(property, id.Value);
            if (item.IsFailure)
                return item.Error;
            items.Add(item.Value);
        }

        var uri = new Uri($"v1/sources/{Uri.EscapeDataString(sourceId.Value)}/properties", UriKind.Relative);
        return await OcctooTransport.Send(_httpClient, _requestTimeout,
                OcctooTransport.Request(HttpMethod.Patch, uri, new UpsertSourcePropertiesDto(items),
                    SourcesJsonContext.Default.UpsertSourcePropertiesDto),
                "upsert source properties", SourcesJsonContext.Default.SourcePropertiesDto, cancellationToken, SourceTag(sourceId))
            .MapResponse(IReadOnlyList<SourceProperty> (dto) => [.. OcctooTransport.Elements(dto.Items, "items").Select(item => item.ToModel())])
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Deletes a property through its cleanup workflow. Success means the
    /// deletion was accepted; the property reports
    /// <see cref="SourcePropertyState.Deleting"/> until it is gone.
    /// </summary>
    public Task<UnitResult<OcctooError>> DeleteProperty(
        SourceId sourceId,
        PropertyId propertyId,
        CancellationToken cancellationToken = default) =>
        OcctooTransport.Send(_httpClient, _requestTimeout, OcctooTransport.Request(HttpMethod.Delete, PropertyUri(sourceId, propertyId)),
            "delete source property", cancellationToken, PropertyTag(sourceId, propertyId));

    /// <summary>
    /// Starts deleting several properties and their values, like
    /// <see cref="DeleteProperty"/> for each. At least one id is required.
    /// </summary>
    public Task<UnitResult<OcctooError>> DeleteProperties(
        SourceId sourceId,
        IReadOnlyList<PropertyId> propertyIds,
        CancellationToken cancellationToken = default)
    {
        if (propertyIds is null or { Count: 0 })
            return Task.FromResult(UnitResult.Failure<OcctooError>(new ValidationError("At least one property id is required.")));

        var uri = new QueryString($"v1/sources/{Uri.EscapeDataString(sourceId.Value)}/properties")
            .AddEach("id", [.. propertyIds.Select(id => id.Value)])
            .ToUri();
        return OcctooTransport.Send(_httpClient, _requestTimeout, OcctooTransport.Request(HttpMethod.Delete, uri),
            "delete source properties", cancellationToken, SourceTag(sourceId));
    }

    /// <summary>
    /// Reads one page of a source's folders, root included, ordered by path.
    /// A <paramref name="parentId"/> narrows it to that folder's direct
    /// children; keep it when following <see cref="Page{T}.Next"/>.
    /// </summary>
    public Task<Result<Page<SourceFolder>, OcctooError>> ListFolders(
        SourceId sourceId,
        Maybe<FolderId> parentId = default,
        PageRequest? page = null,
        CancellationToken cancellationToken = default)
    {
        page ??= new PageRequest();
        var uri = new QueryString($"v1/sources/{Uri.EscapeDataString(sourceId.Value)}/folders")
            .Add("parentId", parentId.Map(id => id.Value))
            .Add(page)
            .ToUri();

        return Pages.Validate(page)
            .Bind(() => OcctooTransport.Send(
                _httpClient,
                _requestTimeout,
                OcctooTransport.Request(HttpMethod.Get, uri),
                "list source folders",
                SourcesJsonContext.Default.ForwardPageDtoSourceFolderDto,
                cancellationToken,
                [new("occtoo.source.id", sourceId.Value), new("occtoo.page.limit", page.Limit)]))
            .MapResponse(result => Pages.ToPage(result.Items, result.After, result.TotalCount, dto => dto.ToModel()));
    }

    /// <summary>Reads one folder of a source.</summary>
    public Task<Result<SourceFolder, OcctooError>> GetFolder(
        SourceId sourceId,
        FolderId folderId,
        CancellationToken cancellationToken = default) =>
        OcctooTransport.Send(
                _httpClient,
                _requestTimeout,
                OcctooTransport.Request(
                    HttpMethod.Get,
                    new Uri($"v1/sources/{Uri.EscapeDataString(sourceId.Value)}/folders/{folderId.Value:D}", UriKind.Relative)),
                "get source folder",
                SourcesJsonContext.Default.SourceFolderDto,
                cancellationToken,
                [new("occtoo.source.id", sourceId.Value), new("occtoo.folder.id", folderId.Value)])
            .MapResponse(dto => dto.ToModel());

    /// <summary>Creates a folder under <see cref="CreateSourceFolder.ParentId"/>.</summary>
    public Task<Result<SourceFolder, OcctooError>> CreateFolder(
        SourceId sourceId,
        CreateSourceFolder folder,
        CancellationToken cancellationToken = default)
    {
        if (folder is null || string.IsNullOrWhiteSpace(folder.DisplayName))
            return Task.FromResult(Result.Failure<SourceFolder, OcctooError>(new ValidationError("A folder display name is required.")));

        var body = new CreateSourceFolderDto(folder.ParentId.Value, folder.DisplayName, folder.SafeName.Value);
        return OcctooTransport.Send(_httpClient, _requestTimeout,
                OcctooTransport.Request(HttpMethod.Post, FoldersUri(sourceId), body, SourcesJsonContext.Default.CreateSourceFolderDto),
                "create source folder", SourcesJsonContext.Default.SourceFolderDto, cancellationToken, SourceTag(sourceId))
            .MapResponse(dto => dto.ToModel());
    }

    /// <summary>Changes a folder's display name. The root folder can't be renamed.</summary>
    public Task<Result<SourceFolder, OcctooError>> RenameFolder(
        SourceId sourceId,
        FolderId folderId,
        string displayName,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(displayName))
            return Task.FromResult(Result.Failure<SourceFolder, OcctooError>(new ValidationError("A folder display name is required.")));

        return OcctooTransport.Send(_httpClient, _requestTimeout,
                OcctooTransport.Request(HttpMethod.Patch, FolderUri(sourceId, folderId), new UpdateSourceFolderDto(displayName),
                    SourcesJsonContext.Default.UpdateSourceFolderDto),
                "rename source folder", SourcesJsonContext.Default.SourceFolderDto, cancellationToken, FolderTag(sourceId, folderId))
            .MapResponse(dto => dto.ToModel());
    }

    /// <summary>
    /// Moves a folder, with its subfolders, under another folder of the same
    /// source. The root folder can't be moved.
    /// </summary>
    public Task<Result<SourceFolder, OcctooError>> MoveFolder(
        SourceId sourceId,
        FolderId folderId,
        FolderId newParentId,
        CancellationToken cancellationToken = default) =>
        OcctooTransport.Send(_httpClient, _requestTimeout,
                OcctooTransport.Request(HttpMethod.Post,
                    new Uri($"{FolderUri(sourceId, folderId)}/move", UriKind.Relative),
                    new MoveSourceFolderDto(newParentId.Value), SourcesJsonContext.Default.MoveSourceFolderDto),
                "move source folder", SourcesJsonContext.Default.SourceFolderDto, cancellationToken, FolderTag(sourceId, folderId))
            .MapResponse(dto => dto.ToModel());

    /// <summary>Deletes a folder. The root folder can't be deleted.</summary>
    public Task<UnitResult<OcctooError>> DeleteFolder(
        SourceId sourceId,
        FolderId folderId,
        CancellationToken cancellationToken = default) =>
        OcctooTransport.Send(_httpClient, _requestTimeout, OcctooTransport.Request(HttpMethod.Delete, FolderUri(sourceId, folderId)),
            "delete source folder", cancellationToken, FolderTag(sourceId, folderId));

    private static Uri FoldersUri(SourceId sourceId) =>
        new($"v1/sources/{Uri.EscapeDataString(sourceId.Value)}/folders", UriKind.Relative);

    private static Uri FolderUri(SourceId sourceId, FolderId folderId) =>
        new($"v1/sources/{Uri.EscapeDataString(sourceId.Value)}/folders/{folderId.Value:D}", UriKind.Relative);

    private static KeyValuePair<string, object?>[] FolderTag(SourceId sourceId, FolderId folderId) =>
        [new("occtoo.source.id", sourceId.Value), new("occtoo.folder.id", folderId.Value)];

    private static KeyValuePair<string, object?>[] SourceTag(SourceId sourceId) => [new("occtoo.source.id", sourceId.Value)];

    private static KeyValuePair<string, object?>[] PropertyTag(SourceId sourceId, PropertyId propertyId) =>
        [new("occtoo.source.id", sourceId.Value), new("occtoo.property.id", propertyId.Value)];

    // ── Reading entries ────────────────────────────────────────────────────

    /// <summary>The most ids one <see cref="GetEntries"/> call may request.</summary>
    public const int MaxEntriesPerRead = 100;

    /// <summary>
    /// Reads one stored entry, with values typed by the source's current
    /// property configuration. A deleted or unknown entry is a
    /// <see cref="NotFoundError"/>; a stored value that cannot be represented
    /// as its configured type is a <see cref="ConflictError"/> from the API, or a
    /// <see cref="DataTypeError"/> when the SDK cannot represent it.
    /// </summary>
    public Task<Result<StoredSourceEntry, OcctooError>> GetEntry(
        SourceId sourceId,
        EntryId entryId,
        CancellationToken cancellationToken = default) =>
        OcctooTransport.Send(_httpClient, _requestTimeout,
                OcctooTransport.Request(HttpMethod.Get, EntryUri(sourceId, entryId)),
                "get source entry", SourceEntriesJsonContext.Default.StoredEntryDto, cancellationToken,
                [new("occtoo.source.id", sourceId.Value), new("occtoo.entry.id", entryId.Value)])
            .MapResponse(dto => dto.ToModel());

    /// <summary>
    /// Reads up to <see cref="MaxEntriesPerRead"/> stored entries by id in one
    /// request. Results follow the requested order; ids that are missing or
    /// deleted are simply absent, so a shorter list is not a failure.
    /// </summary>
    public Task<Result<IReadOnlyList<StoredSourceEntry>, OcctooError>> GetEntries(
        SourceId sourceId,
        IReadOnlyList<EntryId> entryIds,
        CancellationToken cancellationToken = default)
    {
        if (entryIds is null or { Count: 0 })
            return Task.FromResult(Result.Failure<IReadOnlyList<StoredSourceEntry>, OcctooError>(
                new ValidationError("At least one entry id is required.")));

        if (entryIds.Count > MaxEntriesPerRead)
            return Task.FromResult(Result.Failure<IReadOnlyList<StoredSourceEntry>, OcctooError>(
                new ValidationError($"At most {MaxEntriesPerRead} entry ids can be read per request.")));

        var uri = new QueryString($"v1/sources/{Uri.EscapeDataString(sourceId.Value)}/entries")
            .AddEach("id", [.. entryIds.Select(id => id.Value)])
            .ToUri();

        return OcctooTransport.Send(_httpClient, _requestTimeout, OcctooTransport.Request(HttpMethod.Get, uri), "get source entries",
                SourceEntriesJsonContext.Default.StoredEntriesDto, cancellationToken,
                [new("occtoo.source.id", sourceId.Value), new("occtoo.entry.count", entryIds.Count)])
            .MapResponse(IReadOnlyList<StoredSourceEntry> (dto) => [.. OcctooTransport.Elements(dto.Items, "items").Select(item => item.ToModel())]);
    }

    /// <summary>The most entries one <see cref="SearchEntries"/> page may hold.</summary>
    public const int MaxEntriesPerPage = 500;

    /// <summary>
    /// Reads one page of a source's stored entries, all of them or those a
    /// condition matches, in entry id order. A page can be shorter than the
    /// limit, or empty, and still have more after it: follow
    /// <see cref="Page{T}.Next"/> until it is absent.
    /// </summary>
    public Task<Result<Page<StoredSourceEntry>, OcctooError>> SearchEntries(
        SourceId sourceId,
        SourceEntrySearch? search = null,
        CancellationToken cancellationToken = default)
    {
        search ??= new SourceEntrySearch();
        if (search.Limit is < 1 or > MaxEntriesPerPage)
            return Task.FromResult(Result.Failure<Page<StoredSourceEntry>, OcctooError>(
                new ValidationError($"Limit must be between 1 and {MaxEntriesPerPage}.")));

        var body = new SearchSourceEntriesDto(
            search.Where.Map(WhereJson.Element).GetValueOrDefault(),
            search.Limit,
            search.After.Map(cursor => cursor.Value).GetValueOrDefault());
        var request = OcctooTransport.Request(HttpMethod.Post, new Uri($"{SourceUri(sourceId)}/entries/search", UriKind.Relative),
            body, SourceEntriesJsonContext.Default.SearchSourceEntriesDto);

        // A search changes nothing, so it is safe to resend after a transient failure.
        request.Options.Set(OcctooResilience.Replayable, true);

        return OcctooTransport.Send(_httpClient, _requestTimeout, request, "search source entries",
                SourceEntriesJsonContext.Default.StoredEntriesDto, cancellationToken,
                [new("occtoo.source.id", sourceId.Value), new("occtoo.page.limit", search.Limit)])
            .MapResponse(dto => Pages.ToPage(dto.Items, dto.After, null, entry => entry.ToModel()));
    }

    private static Uri EntryUri(SourceId sourceId, EntryId entryId) =>
        new($"v1/sources/{Uri.EscapeDataString(sourceId.Value)}/entries/{Uri.EscapeDataString(entryId.Value)}", UriKind.Relative);

    private static Uri SourceUri(SourceId sourceId) =>
        new($"v1/sources/{Uri.EscapeDataString(sourceId.Value)}", UriKind.Relative);

    private static Uri PropertyUri(SourceId sourceId, PropertyId propertyId) =>
        new($"v1/sources/{Uri.EscapeDataString(sourceId.Value)}/properties/{Uri.EscapeDataString(propertyId.Value)}", UriKind.Relative);

    private static IngestReceipt ToReceipt(TypedIngestAcceptedDto accepted)
    {
        if (accepted is not { SourceId.Length: > 0 })
            throw new MalformedResponseException("The batch was accepted but its receipt names no source.");

        return new IngestReceipt(
            IngestCorrelationId.From(accepted.CorrelationId),
            SourceId.From(accepted.SourceId),
            accepted.AcceptedAt,
            accepted.AcceptedEntryCount,
            [
                .. (accepted.NewPropertiesFound ?? []).Select(found => new InferredProperty(
                    PropertyId.From(found.Id ?? "unknown"),
                    Enums.Read<SourcePropertyType>(found.Type),
                    Delimiter.Read(found.Delimiter))),
            ]);
    }
}
