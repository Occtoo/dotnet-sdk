using Microsoft.Extensions.DependencyInjection;
using Occtoo.Authentication;
using Occtoo.DependencyInjection;
using Occtoo.ImageConversions;

namespace Occtoo.Sdk.Tests.ImageConversions;

internal static class ImageConversionsTestSetup
{
    internal const string Id = "3f2b6c1e-8a4d-4c7b-9e2f-1a5b6c7d8e9f";

    internal const string OriginalUrl = "https://tenant.r2.cloudflarestorage.com/conversions/shoe.tif?X-Amz-Signature=abc";

    internal const string DownloadUrl = "https://tenant.r2.cloudflarestorage.com/conversions/shoe.webp?X-Amz-Signature=def";

    internal const string DownloadExpiry = "2099-01-01T00:00:00+00:00";

    internal static readonly ImageConversionId ConversionId = ImageConversionId.From(Guid.Parse(Id));

    internal static readonly ImageConversionParameters Thumbnail =
        new(ImageConversionMode.Fit, ImageOutputFormat.Webp, 80)
        {
            TargetSize = 400,
            AspectRatio = ImageAspectRatio.From("1:1"),
        };

    internal static readonly ImageConversionParameters Padded =
        new(ImageConversionMode.FillBackground, ImageOutputFormat.Jpg, 90)
        {
            TargetSize = 2000,
            AspectRatio = ImageAspectRatio.From("4:3"),
            PaddingPercent = 5,
            Background = ImageBackground.From("FFFFFF"),
        };

    internal static readonly ImageConversionParameters Packshot =
        new(ImageConversionMode.Fit, ImageOutputFormat.Png, 100)
        {
            TargetSize = 4000,
            Enlarge = true,
            Trim = true,
            MinimumSize = 1200,
            Metadata = ImageMetadata.None,
            ColorProfile = ImageColorProfile.Srgb,
        };

    internal const string JobIdValue = "0193a5c4-7e1f-7b2a-9c3d-4e5f60718293";

    internal static readonly ConversionJobId JobId = ConversionJobId.From(Guid.Parse(JobIdValue));

    internal const string ConvertedBody = $$"""
        {
          "url": "{{DownloadUrl}}",
          "expiresAt": "{{DownloadExpiry}}",
          "filename": "shoe.webp",
          "contentType": "image/webp",
          "size": 81234
        }
        """;

    internal const string JobQueuedAt = "2026-11-29T10:14:03.512417+00:00";

    internal static readonly string QueuedJobBody = JobBody("Queued", position: "12");

    internal static readonly string CompletedJobBody = JobBody("Completed", result: ConvertedBody);

    /// <summary>
    /// The job resource Occtoo returns from a convert and a job read, with
    /// <paramref name="position"/>, <paramref name="queuedAt"/>,
    /// <paramref name="result"/> and <paramref name="error"/> as raw JSON.
    /// A null <paramref name="queuedAt"/> leaves the field out.
    /// </summary>
    internal static string JobBody(
        string status,
        string position = "null",
        string? queuedAt = $"\"{JobQueuedAt}\"",
        string result = "null",
        string error = "null") => $$"""
        {
          "id": "{{JobIdValue}}",
          "status": "{{status}}",
          "position": {{position}},
          {{(queuedAt is null ? "" : $"\"queuedAt\": {queuedAt},")}}
          "result": {{result}},
          "error": {{error}}
        }
        """;

    internal const string NotFoundBody = """
        {
          "type": "https://tools.ietf.org/html/rfc9110#section-15.5.5",
          "title": "Not Found",
          "status": 404
        }
        """;

    internal const string ServiceUnavailableBody = """
        {
          "type": "https://tools.ietf.org/html/rfc9110#section-15.6.4",
          "title": "Service Unavailable",
          "status": 503
        }
        """;

    internal const string BadFilenameBody = """
        {
          "type": "https://tools.ietf.org/html/rfc9110#section-15.5.1",
          "title": "Bad Request",
          "status": 400,
          "detail": "The filename is not valid."
        }
        """;

    internal const string TargetSizeRejectedBody = """
        {
          "title": "One or more validation errors occurred.",
          "status": 400,
          "errors": {
            "Parameters.TargetSize": [ "'Target Size' must be between 1 and 8000." ]
          }
        }
        """;

    internal const string PresetIdValue = "web-large";

    internal const string PresetCreatedAt = "2026-09-01T10:00:00+00:00";

    internal const string PresetUpdatedAt = "2026-09-02T10:00:00+00:00";

    internal static readonly ConversionPresetId PresetId = ConversionPresetId.From(PresetIdValue);

    internal const string PresetConflictBody = """
        {
          "type": "https://tools.ietf.org/html/rfc9110#section-15.5.10",
          "title": "Conflict",
          "status": 409
        }
        """;

    internal const string DisplayNameKey = "DisplayName";

    internal const string DisplayNameRejectedBody = $$"""
        {
          "title": "One or more validation errors occurred.",
          "status": 400,
          "errors": {
            "{{DisplayNameKey}}": [ "'Display Name' must be between 2 and 50 characters." ]
          }
        }
        """;

    internal const string PresetDescription = "Large images for product pages";

    /// <summary>
    /// A preset holding <see cref="Padded"/>, with the given values in place
    /// of its own. <paramref name="targetSize"/>, <paramref name="enlarge"/>,
    /// <paramref name="trim"/>, <paramref name="minimumSize"/> and
    /// <paramref name="description"/> are raw JSON; a null
    /// <paramref name="description"/> leaves the field out.
    /// </summary>
    internal static string PresetBody(
        string mode = "FillBackground",
        string targetSize = "2000",
        string aspectRatio = "4:3",
        string enlarge = "false",
        string trim = "false",
        string minimumSize = "null",
        string metadata = "Copyright",
        string colorProfile = "None",
        string? description = null) => $$"""
        {
          "id": "{{PresetIdValue}}",
          "displayName": "Web large",
          {{(description is null ? "" : $"\"description\": {description},")}}
          "version": 2,
          "parameters": {
            "mode": "{{mode}}",
            "targetSize": {{targetSize}},
            "aspectRatio": "{{aspectRatio}}",
            "paddingPercent": 5,
            "background": "FFFFFF",
            "outputFormat": "Jpg",
            "quality": 90,
            "enlarge": {{enlarge}},
            "trim": {{trim}},
            "minimumSize": {{minimumSize}},
            "metadata": "{{metadata}}",
            "colorProfile": "{{colorProfile}}"
          },
          "createdAt": "{{PresetCreatedAt}}",
          "updatedAt": "{{PresetUpdatedAt}}"
        }
        """;

    /// <summary>A page of one preset, followed by <paramref name="after"/> when it's set.</summary>
    internal static string PresetPage(string? after) => $$"""
        {
          "items": [ {{PresetBody()}} ],
          "after": {{(after is null ? "null" : $"\"{after}\"")}},
          "totalCount": null
        }
        """;

    /// <summary>The create response, accepting originals smaller than <paramref name="maxFileSize"/> bytes.</summary>
    internal static string Created(long maxFileSize = 33554432) => $$"""
        {
          "id": "{{Id}}",
          "uploadUrl": "{{OriginalUrl}}",
          "uploadExpiresAt": "2099-01-01T00:00:00+00:00",
          "maxFileSize": {{maxFileSize}}
        }
        """;

    /// <summary>
    /// A client whose pipeline retries a failed request, built the way
    /// dependency injection builds it.
    /// </summary>
    internal static OcctooClient RetryingClient(StubHandler api)
    {
        var options = new OcctooClientOptions
        {
            Credential = OcctooCredential.ApiKey(ApiKey.From("key-1")),
            Resilience = new OcctooResilienceOptions
            {
                MaxRetryAttempts = 3,
                BaseDelay = TimeSpan.FromMilliseconds(1),
                UseJitter = false,
            },
        };

        var services = new ServiceCollection();
        services.AddOcctooClient(_ => options);
        services
            .AddHttpClient(OcctooServiceCollectionExtensions.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => api);

        return services.BuildServiceProvider().GetRequiredService<OcctooClient>();
    }
}
