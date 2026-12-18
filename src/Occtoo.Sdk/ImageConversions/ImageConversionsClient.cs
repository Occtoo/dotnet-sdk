using System.Diagnostics;
using CSharpFunctionalExtensions;
using Occtoo.Assets;
using Occtoo.Assets.Internal;
using Occtoo.Http.Internal;
using Occtoo.ImageConversions.Internal;
using Occtoo.Telemetry;

namespace Occtoo.ImageConversions;

/// <summary>
/// Upload an image once with <see cref="Upload"/>, then convert it as often as
/// you like, either with your own parameters:
/// <see cref="Convert(ImageConversionId, ImageConversionParameters, CancellationToken)"/>
/// or with one of the tenant's presets:
/// <see cref="Convert(ImageConversionId, ConversionPresetId, CancellationToken)"/>.
/// Each convert queues a conversion; read its result with <see cref="GetJob"/>.
/// This client also manages the tenant's conversion presets.
/// </summary>
/// <remarks>
/// Occtoo deletes the original a day after the upload. Uploading, converting,
/// reading a conversion with <see cref="GetJob"/> and changing presets need
/// <see cref="Authentication.OcctooScopes.WriteMedia"/>; reading presets needs
/// <see cref="Authentication.OcctooScopes.ReadMedia"/>.
/// </remarks>
public sealed class ImageConversionsClient
{
    private const string UploadOperation = "upload image";
    private const string RequestOperation = "request image conversion";
    private const string ConvertOperation = "convert image";
    private const string GetJobOperation = "get conversion job";
    private const string ListPresetsOperation = "list conversion presets";
    private const string GetPresetOperation = "get conversion preset";
    private const string CreatePresetOperation = "create conversion preset";
    private const string UpdatePresetOperation = "update conversion preset";
    private const string DeletePresetOperation = "delete conversion preset";

    private const string IdTag = "occtoo.image_conversions.id";
    private const string BytesTag = "occtoo.image_conversions.bytes";
    private const string PresetTag = "occtoo.image_conversions.preset";
    private const string JobTag = "occtoo.image_conversions.job";
    private const string StatusTag = "occtoo.image_conversions.status";

    private static readonly Uri ImageConversionsUri = new("v1/image-conversions", UriKind.Relative);
    private static readonly Uri PresetsUri = new("v1/conversion-presets", UriKind.Relative);

    private readonly HttpClient _httpClient;
    private readonly Lazy<HttpClient> _uploadHttpClient;
    private readonly TimeSpan _requestTimeout;

    internal ImageConversionsClient(
        HttpClient httpClient,
        Lazy<HttpClient> uploadHttpClient,
        TimeSpan requestTimeout)
    {
        _httpClient = httpClient;
        _uploadHttpClient = uploadHttpClient;
        _requestTimeout = requestTimeout;
    }

    /// <summary>
    /// Uploads an image to convert.
    /// </summary>
    /// <param name="content">The image's bytes.</param>
    /// <param name="filename">The image's filename, such as <c>shoe.tif</c>.</param>
    /// <param name="cancellationToken">Cancels the upload.</param>
    /// <returns>
    /// The id to pass to
    /// <see cref="Convert(ImageConversionId, ImageConversionParameters, CancellationToken)"/>
    /// or <see cref="Convert(ImageConversionId, ConversionPresetId, CancellationToken)"/>,
    /// or why the upload failed:
    /// <list type="bullet">
    /// <item><description>
    /// <see cref="ValidationError"/>: the content's length is unknown, the
    /// content isn't smaller than the maximum Occtoo accepts, or Occtoo refuses
    /// the filename.
    /// </description></item>
    /// <item><description>
    /// <see cref="AuthenticationError"/> or <see cref="ForbiddenError"/>: the
    /// credential is refused or lacks the scope.
    /// </description></item>
    /// <item><description>
    /// <see cref="ServerError"/>: Occtoo failed.
    /// </description></item>
    /// </list>
    /// </returns>
    /// <remarks>
    /// Nothing is resent. After a <see cref="TransientError"/>, upload again.
    /// </remarks>
    public async Task<Result<ImageConversionId, OcctooError>> Upload(
        AssetContent content,
        AssetFilename filename,
        CancellationToken cancellationToken = default)
    {
        if (content is null)
            return new ValidationError("Content is required.");

        using var activity = OcctooTelemetry.Source.StartActivity(UploadOperation, ActivityKind.Client);

        return await content.ResolveLength()
            .Ensure(
                length => length >= 0,
                length => new ValidationError(
                    $"The content states a length of {length} bytes. A length can't be negative."))
            .Bind(length => RequestUpload(filename, cancellationToken)
                .Map(target => (Target: target, Length: length)))
            .Tap(upload => activity?.SetTag(IdTag, upload.Target.Id.Value.ToString("D")))
            .Ensure(
                upload => upload.Length < upload.Target.MaxFileSize,
                upload => new ValidationError(
                    $"The content is {upload.Length} bytes. An image to convert must be smaller than "
                    + $"{upload.Target.MaxFileSize} bytes."))
            .Check(upload => BlobTransfer.Put(
                _uploadHttpClient.Value,
                upload.Target.Url,
                filename.Value,
                content,
                upload.Length,
                Timeout.InfiniteTimeSpan,
                progress: null,
                cancellationToken))
            .Tap(upload => activity?.SetTag(BytesTag, upload.Length))
            .Map(upload => upload.Target.Id)
            .TapError(error => OcctooTelemetry.Fail(activity, error))
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Queues a conversion of an uploaded image and returns the job's id to
    /// read with <see cref="GetJob"/>.
    /// </summary>
    /// <param name="id">The id <see cref="Upload"/> returned.</param>
    /// <param name="parameters">How to convert the image.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>
    /// The job's id, or why the conversion wasn't queued:
    /// <list type="bullet">
    /// <item><description>
    /// <see cref="ValidationError"/>: a parameter Occtoo refuses, keyed in
    /// <see cref="ValidationError.Failures"/> by its name, such as
    /// <c>Parameters.TargetSize</c> or <c>Parameters.AspectRatio</c>, also
    /// when the mode requires it and it's left out, or
    /// <c>Parameters.MinimumSize</c> or <c>Parameters.Enlarge</c> when it
    /// can't be combined with the other settings. Without keys: the original
    /// is 32 MiB or more.
    /// </description></item>
    /// <item><description>
    /// <see cref="NotFoundError"/>: the original is unknown, not uploaded yet,
    /// or already deleted.
    /// </description></item>
    /// <item><description>
    /// <see cref="AuthenticationError"/> or <see cref="ForbiddenError"/>: the
    /// credential is refused or lacks the scope.
    /// </description></item>
    /// <item><description>
    /// <see cref="ServerError"/>: Occtoo failed.
    /// </description></item>
    /// </list>
    /// </returns>
    /// <remarks>
    /// Nothing is resent after a <c>5xx</c> or a timeout, and such a call may
    /// still have queued a conversion. Every call queues a new one.
    /// </remarks>
    public async Task<Result<ConversionJobId, OcctooError>> Convert(
        ImageConversionId id,
        ImageConversionParameters parameters,
        CancellationToken cancellationToken = default)
    {
        if (parameters is null)
            return new ValidationError("Conversion parameters are required.");

        return await SendConvert(
                id,
                new ConvertImageDto { Parameters = ToParametersDto(parameters) },
                [new(IdTag, id.Value.ToString("D"))],
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Queues a conversion of an uploaded image with one of the tenant's
    /// conversion presets and returns the job's id to read with
    /// <see cref="GetJob"/>.
    /// </summary>
    /// <param name="id">The id <see cref="Upload"/> returned.</param>
    /// <param name="preset">The id of the preset to convert with.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>
    /// The job's id, or why the conversion wasn't queued:
    /// <list type="bullet">
    /// <item><description>
    /// <see cref="ValidationError"/>: the original is 32 MiB or more.
    /// </description></item>
    /// <item><description>
    /// <see cref="NotFoundError"/>: the original is unknown, not uploaded yet,
    /// already deleted, or no preset has the id. The error doesn't say which.
    /// </description></item>
    /// <item><description>
    /// <see cref="AuthenticationError"/> or <see cref="ForbiddenError"/>: the
    /// credential is refused or lacks the scope.
    /// </description></item>
    /// <item><description>
    /// <see cref="ServerError"/>: Occtoo failed.
    /// </description></item>
    /// </list>
    /// </returns>
    /// <remarks>
    /// Nothing is resent after a <c>5xx</c> or a timeout, and such a call may
    /// still have queued a conversion. Every call queues a new one.
    /// </remarks>
    public Task<Result<ConversionJobId, OcctooError>> Convert(
        ImageConversionId id,
        ConversionPresetId preset,
        CancellationToken cancellationToken = default) =>
        SendConvert(
            id,
            new ConvertImageDto { Preset = preset.Value },
            [new(IdTag, id.Value.ToString("D")), new(PresetTag, preset.Value)],
            cancellationToken);

    /// <summary>
    /// Reads a queued conversion: its status, the converted image once it
    /// completed, or why it failed.
    /// </summary>
    /// <param name="job">
    /// The id returned by
    /// <see cref="Convert(ImageConversionId, ImageConversionParameters, CancellationToken)"/>
    /// or <see cref="Convert(ImageConversionId, ConversionPresetId, CancellationToken)"/>.
    /// </param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>
    /// The job, failed conversions included, or why the read failed:
    /// <list type="bullet">
    /// <item><description>
    /// <see cref="NotFoundError"/>: no job with the id, or the job's result is
    /// no longer kept.
    /// </description></item>
    /// <item><description>
    /// <see cref="AuthenticationError"/> or <see cref="ForbiddenError"/>: the
    /// credential is refused or lacks the scope.
    /// </description></item>
    /// <item><description>
    /// <see cref="ServerError"/>: Occtoo failed.
    /// </description></item>
    /// </list>
    /// </returns>
    /// <remarks>
    /// Poll every second or two until the job is
    /// <see cref="ConversionJobStatus.Completed"/> or
    /// <see cref="ConversionJobStatus.Failed"/>. How long that takes depends
    /// on how much Occtoo is converting at the time. A job can go back to
    /// <see cref="ConversionJobStatus.Queued"/> when Occtoo retries it. While
    /// the job is queued, <see cref="ConversionJob.Position"/> estimates how
    /// many conversions are ahead of it. Every read of a completed job returns
    /// a new link that lasts an hour. A job stays readable for at least a day
    /// after it finishes.
    /// </remarks>
    public Task<Result<ConversionJob, OcctooError>> GetJob(
        ConversionJobId job,
        CancellationToken cancellationToken = default) =>
        OcctooTransport
            .Send(
                _httpClient,
                _requestTimeout,
                OcctooTransport.Request(
                    HttpMethod.Get,
                    new($"v1/image-conversions/jobs/{job.Value:D}", UriKind.Relative)),
                GetJobOperation,
                ImageConversionsJsonContext.Default.ConversionJobDto,
                cancellationToken,
                [new(JobTag, job.Value.ToString("D"))],
                read => [new(StatusTag, read.Status)])
            .MapResponse(ToJob);

    /// <summary>
    /// Reads one page of the tenant's conversion presets, ordered by id.
    /// </summary>
    /// <param name="page">Where to read from and how much; absent reads the first 50.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>
    /// The page, or why the read failed:
    /// <list type="bullet">
    /// <item><description>
    /// <see cref="ValidationError"/>: the limit isn't from 1 to 200, or Occtoo
    /// refuses the cursor, keyed in <see cref="ValidationError.Failures"/> as
    /// <c>after</c>.
    /// </description></item>
    /// <item><description>
    /// <see cref="AuthenticationError"/> or <see cref="ForbiddenError"/>: the
    /// credential is refused or lacks the scope.
    /// </description></item>
    /// <item><description>
    /// <see cref="ServerError"/>: Occtoo failed.
    /// </description></item>
    /// </list>
    /// </returns>
    public Task<Result<Page<ConversionPreset>, OcctooError>> ListPresets(
        PageRequest? page = null,
        CancellationToken cancellationToken = default)
    {
        page ??= new PageRequest();
        var uri = new QueryString("v1/conversion-presets")
            .Add(page)
            .ToUri();

        return Pages.Validate(page)
            .Bind(() => OcctooTransport.Send(
                _httpClient,
                _requestTimeout,
                OcctooTransport.Request(HttpMethod.Get, uri),
                ListPresetsOperation,
                ImageConversionsJsonContext.Default.ForwardPageDtoConversionPresetDto,
                cancellationToken,
                [new("occtoo.page.limit", page.Limit)]))
            .MapResponse(presets => Pages.ToPage(
                presets.Items ?? throw new MalformedResponseException("'items' is missing."),
                presets.After,
                presets.TotalCount,
                ToPreset));
    }

    /// <summary>
    /// Reads one conversion preset.
    /// </summary>
    /// <param name="id">The preset's id.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>
    /// The preset, or why the read failed:
    /// <list type="bullet">
    /// <item><description>
    /// <see cref="NotFoundError"/>: no preset has the id.
    /// </description></item>
    /// <item><description>
    /// <see cref="AuthenticationError"/> or <see cref="ForbiddenError"/>: the
    /// credential is refused or lacks the scope.
    /// </description></item>
    /// <item><description>
    /// <see cref="ServerError"/>: Occtoo failed.
    /// </description></item>
    /// </list>
    /// </returns>
    public Task<Result<ConversionPreset, OcctooError>> GetPreset(
        ConversionPresetId id,
        CancellationToken cancellationToken = default) =>
        OcctooTransport
            .Send(
                _httpClient,
                _requestTimeout,
                OcctooTransport.Request(HttpMethod.Get, PresetUri(id)),
                GetPresetOperation,
                ImageConversionsJsonContext.Default.ConversionPresetDto,
                cancellationToken,
                [new(PresetTag, id.Value)])
            .MapResponse(ToPreset);

    /// <summary>
    /// Creates a conversion preset.
    /// </summary>
    /// <param name="id">The new preset's id. It can't change later.</param>
    /// <param name="displayName">The new preset's display name.</param>
    /// <param name="parameters">How the preset converts an image.</param>
    /// <param name="description">The new preset's description. None when omitted.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>
    /// The created preset, or why the create failed:
    /// <list type="bullet">
    /// <item><description>
    /// <see cref="ValidationError"/>: a value Occtoo refuses, keyed in
    /// <see cref="ValidationError.Failures"/> as <c>Id</c>,
    /// <c>DisplayName</c>, <c>Description</c> or a parameter's name, such as
    /// <c>Parameters.TargetSize</c> or <c>Parameters.AspectRatio</c>, also
    /// when the mode requires it and it's left out, or
    /// <c>Parameters.MinimumSize</c> or <c>Parameters.Enlarge</c> when it
    /// can't be combined with the other settings.
    /// </description></item>
    /// <item><description>
    /// <see cref="ConflictError"/>: a preset with the id already exists.
    /// </description></item>
    /// <item><description>
    /// <see cref="AuthenticationError"/> or <see cref="ForbiddenError"/>: the
    /// credential is refused or lacks the scope.
    /// </description></item>
    /// <item><description>
    /// <see cref="ServerError"/>: Occtoo failed.
    /// </description></item>
    /// </list>
    /// </returns>
    public async Task<Result<ConversionPreset, OcctooError>> CreatePreset(
        ConversionPresetId id,
        ConversionPresetDisplayName displayName,
        ImageConversionParameters parameters,
        Maybe<string> description = default,
        CancellationToken cancellationToken = default)
    {
        if (parameters is null)
            return new ValidationError("Conversion parameters are required.");

        return await OcctooTransport
            .Send(
                _httpClient,
                _requestTimeout,
                OcctooTransport.Request(
                    HttpMethod.Post,
                    PresetsUri,
                    new(id.Value, displayName.Value, description.GetValueOrDefault(), ToParametersDto(parameters)),
                    ImageConversionsJsonContext.Default.CreateConversionPresetDto),
                CreatePresetOperation,
                ImageConversionsJsonContext.Default.ConversionPresetDto,
                cancellationToken,
                [new(PresetTag, id.Value)])
            .MapResponse(ToPreset)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Replaces a conversion preset's display name, parameters and description.
    /// </summary>
    /// <param name="id">The preset's id.</param>
    /// <param name="displayName">The preset's new display name.</param>
    /// <param name="parameters">How the preset converts an image from now on.</param>
    /// <param name="description">
    /// The preset's new description. <c>None</c>, empty or whitespace clears
    /// it; pass the <see cref="ConversionPreset.Description"/> you read to
    /// keep it.
    /// </param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>
    /// The updated preset, or why the update failed:
    /// <list type="bullet">
    /// <item><description>
    /// <see cref="ValidationError"/>: a value Occtoo refuses, keyed in
    /// <see cref="ValidationError.Failures"/> as <c>DisplayName</c>,
    /// <c>Description</c> or a parameter's name, such as
    /// <c>Parameters.TargetSize</c> or <c>Parameters.AspectRatio</c>, also
    /// when the mode requires it and it's left out, or
    /// <c>Parameters.MinimumSize</c> or <c>Parameters.Enlarge</c> when it
    /// can't be combined with the other settings.
    /// </description></item>
    /// <item><description>
    /// <see cref="NotFoundError"/>: no preset has the id.
    /// </description></item>
    /// <item><description>
    /// <see cref="AuthenticationError"/> or <see cref="ForbiddenError"/>: the
    /// credential is refused or lacks the scope.
    /// </description></item>
    /// <item><description>
    /// <see cref="ServerError"/>: Occtoo failed.
    /// </description></item>
    /// </list>
    /// </returns>
    public async Task<Result<ConversionPreset, OcctooError>> UpdatePreset(
        ConversionPresetId id,
        ConversionPresetDisplayName displayName,
        ImageConversionParameters parameters,
        Maybe<string> description,
        CancellationToken cancellationToken = default)
    {
        if (parameters is null)
            return new ValidationError("Conversion parameters are required.");

        return await OcctooTransport
            .Send(
                _httpClient,
                _requestTimeout,
                OcctooTransport.Request(
                    HttpMethod.Put,
                    PresetUri(id),
                    new(displayName.Value, description.GetValueOrDefault(), ToParametersDto(parameters)),
                    ImageConversionsJsonContext.Default.UpdateConversionPresetDto),
                UpdatePresetOperation,
                ImageConversionsJsonContext.Default.ConversionPresetDto,
                cancellationToken,
                [new(PresetTag, id.Value)])
            .MapResponse(ToPreset)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Deletes a conversion preset. Deleting a preset that doesn't exist
    /// succeeds.
    /// </summary>
    /// <param name="id">The preset's id.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>
    /// Success, or why the delete failed:
    /// <list type="bullet">
    /// <item><description>
    /// <see cref="ConflictError"/>: a card definition still uses the preset.
    /// </description></item>
    /// <item><description>
    /// <see cref="NotFoundError"/>: a change made at the same time interfered
    /// with the delete. <c>GetPreset</c> tells you whether the preset is still
    /// there.
    /// </description></item>
    /// <item><description>
    /// <see cref="AuthenticationError"/> or <see cref="ForbiddenError"/>: the
    /// credential is refused or lacks the scope.
    /// </description></item>
    /// <item><description>
    /// <see cref="ServerError"/>: Occtoo failed.
    /// </description></item>
    /// </list>
    /// </returns>
    public Task<UnitResult<OcctooError>> DeletePreset(
        ConversionPresetId id,
        CancellationToken cancellationToken = default) =>
        OcctooTransport.Send(
            _httpClient,
            _requestTimeout,
            OcctooTransport.Request(HttpMethod.Delete, PresetUri(id)),
            DeletePresetOperation,
            cancellationToken,
            [new(PresetTag, id.Value)]);

    private Task<Result<UploadTarget, OcctooError>> RequestUpload(
        AssetFilename filename,
        CancellationToken cancellationToken) =>
        OcctooTransport
            .Send(
                _httpClient,
                _requestTimeout,
                OcctooTransport.Request(
                    HttpMethod.Post,
                    ImageConversionsUri,
                    new(filename.Value),
                    ImageConversionsJsonContext.Default.RequestImageConversionDto),
                RequestOperation,
                ImageConversionsJsonContext.Default.ImageConversionCreatedDto,
                cancellationToken,
                responseTags: created => [new(IdTag, created.Id.ToString("D"))])
            .MapResponse(created => new UploadTarget(ImageConversionId.From(created.Id), created.UploadUrl, created.MaxFileSize));

    private Task<Result<ConversionJobId, OcctooError>> SendConvert(
        ImageConversionId id,
        ConvertImageDto body,
        IReadOnlyList<KeyValuePair<string, object?>> tags,
        CancellationToken cancellationToken) =>
        OcctooTransport
            .Send(
                _httpClient,
                _requestTimeout,
                OcctooTransport.Request(
                    HttpMethod.Post,
                    new($"v1/image-conversions/{id.Value:D}/convert", UriKind.Relative),
                    body,
                    ImageConversionsJsonContext.Default.ConvertImageDto),
                ConvertOperation,
                ImageConversionsJsonContext.Default.ConversionJobDto,
                cancellationToken,
                tags,
                queued => [new(JobTag, queued.Id.ToString("D"))])
            .MapResponse(queued => ConversionJobId.From(queued.Id));

    private static ConversionJob ToJob(ConversionJobDto job) => new(
        ConversionJobId.From(job.Id),
        Enums.Read<ConversionJobStatus>(job.Status),
        job.Position.HasValue ? Maybe.From(job.Position.Value) : Maybe<int>.None,
        job.QueuedAt,
        job.Result is { } image
            ? Maybe.From(new ConvertedImage(image.Url, image.ExpiresAt, image.Filename, image.ContentType, image.Size))
            : Maybe<ConvertedImage>.None,
        job.Error is { Length: > 0 } error ? Maybe.From(error) : Maybe<string>.None);

    private static ImageConversionParametersDto ToParametersDto(ImageConversionParameters parameters) => new(
        parameters.Mode,
        parameters.TargetSize.HasValue ? parameters.TargetSize.Value : null,
        parameters.AspectRatio.HasValue ? parameters.AspectRatio.Value.Value : null,
        parameters.PaddingPercent.HasValue ? parameters.PaddingPercent.Value : null,
        parameters.Background.HasValue ? parameters.Background.Value.Value : null,
        parameters.OutputFormat,
        parameters.Quality,
        parameters.Enlarge,
        parameters.Trim,
        parameters.MinimumSize.HasValue ? parameters.MinimumSize.Value : null,
        parameters.Metadata,
        parameters.ColorProfile);

    private static ConversionPreset ToPreset(ConversionPresetDto preset)
    {
        var parameters = preset.Parameters
            ?? throw new MalformedResponseException($"Conversion preset '{preset.Id}' has no parameters.");
        var aspectRatio = parameters.AspectRatio is { } ratio
            ? Maybe.From(ImageAspectRatio.From(ratio))
            : Maybe<ImageAspectRatio>.None;
        var background = parameters.Background is { } color
            ? Maybe.From(ImageBackground.From(color))
            : Maybe<ImageBackground>.None;

        return new ConversionPreset(
            ConversionPresetId.From(preset.Id),
            preset.DisplayName,
            preset.Description is { Length: > 0 } description ? Maybe.From(description) : Maybe<string>.None,
            Enums.Read<ImageConversionMode>(parameters.Mode)
                .Bind(
                    mode => Enums.Read<ImageOutputFormat>(parameters.OutputFormat)
                        .Bind(
                            outputFormat => Enums.Read<ImageMetadata>(parameters.Metadata)
                                .Bind(
                                    metadata => Enums.Read<ImageColorProfile>(parameters.ColorProfile)
                                        .Map(
                                            colorProfile => new ImageConversionParameters(mode, outputFormat, parameters.Quality)
                                            {
                                                TargetSize = parameters.TargetSize is { } targetSize ? Maybe.From(targetSize) : Maybe<int>.None,
                                                AspectRatio = aspectRatio,
                                                PaddingPercent = parameters.PaddingPercent is { } padding ? Maybe.From(padding) : Maybe<int>.None,
                                                Background = background,
                                                Enlarge = parameters.Enlarge,
                                                Trim = parameters.Trim,
                                                MinimumSize = parameters.MinimumSize is { } minimumSize ? Maybe.From(minimumSize) : Maybe<int>.None,
                                                Metadata = metadata,
                                                ColorProfile = colorProfile,
                                            })))),
            preset.Version,
            preset.CreatedAt,
            preset.UpdatedAt);
    }

    private static Uri PresetUri(ConversionPresetId id) => new($"v1/conversion-presets/{id.Value}", UriKind.Relative);

    private sealed record UploadTarget(ImageConversionId Id, Uri Url, long MaxFileSize);
}
