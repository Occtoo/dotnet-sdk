using System.Buffers;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using CSharpFunctionalExtensions;
using Occtoo.Http.Internal;

namespace Occtoo.Assets.Internal;

/// <summary>
/// The one request that moves an upload's bytes: a single presigned <c>PUT</c>
/// against the object storage URL Occtoo handed out.
/// </summary>
/// <remarks>
/// The URL carries its own authorization, so this runs on the client's
/// unauthenticated upload transport — an Occtoo token must never reach a
/// storage. The upload is one request and is not resumable.
/// </remarks>
internal static class BlobTransfer
{
    /// <summary>The id Cloudflare stamps on every R2 response; it is what an R2 support ticket starts from.</summary>
    private const string RayIdHeader = "cf-ray";
    private const int MaxBodySnippet = 512;

    internal static async Task<UnitResult<OcctooError>> Put(
        HttpClient httpClient,
        Uri url,
        string filename,
        AssetContent content,
        long length,
        TimeSpan timeout,
        Action<long>? progress,
        CancellationToken cancellationToken)
    {
        var opened = await content.Open(cancellationToken).ConfigureAwait(false);

        return await opened.Match(
            stream => Send(httpClient, url, filename, stream, length, timeout, progress, cancellationToken),
            error => Task.FromResult(UnitResult.Failure(error)))
            .ConfigureAwait(false);
    }

    private static async Task<UnitResult<OcctooError>> Send(
        HttpClient httpClient,
        Uri url,
        string filename,
        Stream opened,
        long length,
        TimeSpan timeout,
        Action<long>? progress,
        CancellationToken cancellationToken)
    {
        // The stream is disposed with the request: what Open returned is the
        // transfer's to close, and a consumer's own stream came back wrapped.
        var stream = progress is not null
            ? new ProgressStream(opened, length, progress)
            : opened;

        using var request = new HttpRequestMessage(HttpMethod.Put, url);
        request.Content = new StreamContent(stream);
        // The stored mime type is Occtoo's reading of the bytes, not this
        // header — but a Content-Length is mandatory, because storage rejects a
        // chunked body.
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        request.Content.Headers.ContentLength = length;

        var sent = await OcctooTransport
            .Send(httpClient, timeout, request, cancellationToken, HttpCompletionOption.ResponseHeadersRead)
            .ConfigureAwait(false);

        return await sent.Match(
            async Task<UnitResult<OcctooError>> (response) =>
            {
                using (response)
                {
                    if (response.IsSuccessStatusCode)
                        return UnitResult.Success<OcctooError>();

                    var body = await ReadSnippet(response, cancellationToken).ConfigureAwait(false);
                    return Classify(response, filename, body);
                }
            },
            error => Task.FromResult(UnitResult.Failure(Unreachable(error, url, filename))))
            .ConfigureAwait(false);
    }

    /// <summary>
    /// A failure with no response behind it. The transport names Occtoo in its
    /// message, which is the wrong service here, so the file and the storage
    /// host are named instead.
    /// </summary>
    private static OcctooError Unreachable(OcctooError error, Uri url, string filename) => error switch
    {
        NetworkError => new NetworkError(
            $"Uploading '{filename}' to storage failed: {url.Host} could not be reached."),
        TimeoutError => new TimeoutError(
            $"Uploading '{filename}' to storage did not finish within the transfer timeout."),
        _ => error,
    };

    /// <summary>
    /// Storage answers in its own vocabulary: an S3 <c>&lt;Error&gt;</c> body
    /// whose <c>Code</c> rides along in the snippet, and a ray id header.
    /// </summary>
    private static OcctooError Classify(HttpResponseMessage response, string filename, string body)
    {
        var prefix = $"Uploading '{filename}' to storage failed";
        var detail = Describe(response, body);

        return response.StatusCode switch
        {
            HttpStatusCode.Forbidden => new AuthenticationError(
                $"{prefix}: the upload link has expired or is not valid. {detail}"),
            HttpStatusCode.NotFound => new NotFoundError(
                $"{prefix}: the object it points at no longer exists. {detail}"),
            HttpStatusCode.BadRequest => new UnexpectedError(
                $"{prefix}: storage rejected the request the SDK built. {detail}",
                (int)response.StatusCode),
            HttpStatusCode.Conflict => new ConflictError($"{prefix}: {detail}"),
            HttpStatusCode.RequestEntityTooLarge => new ValidationError(
                $"{prefix}: the content is larger than storage accepts in one request. {detail}"),
            HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable => new RateLimitError(
                $"{prefix}: storage is busy. {detail}",
                OcctooApiErrors.RetryAfter(response)),
            >= HttpStatusCode.InternalServerError => new ServerError(
                $"{prefix}: {detail}",
                (int)response.StatusCode),
            _ => new UnexpectedError($"{prefix}: {detail}", (int)response.StatusCode),
        };
    }

    private static string Describe(HttpResponseMessage response, string body)
    {
        var description = $"Storage responded {(int)response.StatusCode}";

        if (Header(response, RayIdHeader) is { Length: > 0 } rayId)
            description += $" (cf-ray: {rayId})";

        return body is { Length: > 0 }
            ? $"{description}. {body}"
            : $"{description}.";
    }

    private static string? Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values)
            ? values.FirstOrDefault()
            : null;

    /// <summary>
    /// As much of storage's own error body as goes in a message, and not a byte
    /// more.
    /// </summary>
    /// <remarks>
    /// This is the one response the SDK reads straight off the network rather
    /// than from a buffer: it comes from a host that is not Occtoo, and it can
    /// be happening on several transfers at once. A proxy in front of
    /// storage answering a 403 with a page of HTML is not worth
    /// reading, so the read stops at the snippet.
    /// </remarks>
    private static async Task<string> ReadSnippet(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var scratch = ArrayPool<byte>.Shared.Rent(MaxBodySnippet);

        try
        {
            var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            var read = 0;

            while (read < MaxBodySnippet)
            {
                var count = await stream
                    .ReadAsync(scratch.AsMemory(read, MaxBodySnippet - read), cancellationToken)
                    .ConfigureAwait(false);

                if (count == 0)
                    break;

                read += count;
            }

            // Storage answers XML in UTF-8; a snippet can cut a multi-byte
            // character in half, costing one replacement character in a diagnostic string.
            return Encoding.UTF8.GetString(scratch, 0, read);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return "";
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(scratch);
        }
    }
}
