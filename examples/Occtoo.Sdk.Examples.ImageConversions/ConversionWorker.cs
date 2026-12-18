using System.Globalization;
using CSharpFunctionalExtensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Occtoo;
using Occtoo.Assets;
using Occtoo.ImageConversions;

namespace Occtoo.Sdk.Examples.ImageConversions;

/// <summary>
/// Converts one image with a preset and downloads the result, then stops the
/// host. Any failure is logged and sets the exit code to 1.
/// </summary>
internal sealed class ConversionWorker(
    OcctooClient client,
    OcctooSettings settings,
    IHttpClientFactory httpClients,
    IHostApplicationLifetime lifetime,
    ILogger<ConversionWorker> logger) : BackgroundService
{
    private readonly ConversionPresetId _preset = ConversionPresetId.From(settings.PresetId);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var saved = await GetOrCreatePreset(stoppingToken)
            .Bind(_ => UploadOriginal(stoppingToken))
            .Bind(original => QueueConversion(original, stoppingToken))
            .Bind(job => WaitForJob(job, stoppingToken))
            .Match(
                job => Download(job, stoppingToken),
                error =>
                {
                    logger.LogError("Couldn't convert {Original}: {Error}", settings.Original, error);
                    return Task.FromResult(false);
                });

        if (!saved)
            Environment.ExitCode = 1;

        lifetime.StopApplication();
    }

    // The thumbnail parameters are used only when the preset doesn't exist yet.
    private Task<Result<ConversionPreset, OcctooError>> GetOrCreatePreset(CancellationToken stoppingToken) =>
        client.ImageConversions
            .GetPreset(_preset, stoppingToken)
            .OnFailureCompensate(async error => error is NotFoundError
                ? await client.ImageConversions
                    .CreatePreset(
                        _preset,
                        "SDK example thumbnail",
                        new ImageConversionParameters(ImageConversionMode.Fit, ImageOutputFormat.Webp, Quality: 80)
                        {
                            TargetSize = 400,
                            AspectRatio = ImageAspectRatio.From("1:1"),
                        },
                        "Square WebP thumbnails, 400 px",
                        stoppingToken)
                    .Tap(created => logger.LogInformation("Created the conversion preset '{Preset}'", created.Id.Value))
                : error);

    private Task<Result<ImageConversionId, OcctooError>> UploadOriginal(CancellationToken stoppingToken) =>
        client.ImageConversions
            .Upload(
                AssetContent.FromFile(Path.Combine(AppContext.BaseDirectory, settings.Original)),
                Path.GetFileName(settings.Original),
                stoppingToken)
            .Tap(_ => logger.LogInformation("Uploaded {Original}", settings.Original));

    // Every Convert call queues another conversion.
    private Task<Result<ConversionJobId, OcctooError>> QueueConversion(ImageConversionId original, CancellationToken stoppingToken) =>
        client.ImageConversions
            .Convert(original, _preset, stoppingToken)
            .Tap(job => logger.LogInformation("Queued conversion job {Job} with the preset '{Preset}'", job.Value, _preset.Value));

    // Ctrl+C ends a wait that never finishes.
    private async Task<Result<ConversionJob, OcctooError>> WaitForJob(ConversionJobId id, CancellationToken stoppingToken)
    {
        ConversionJob? job = null;
        do
        {
            await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);

            var read = await client.ImageConversions.GetJob(id, stoppingToken);
            if (read.IsFailure)
            {
                if (read.Error is not TransientError)
                    return read.Error;

                logger.LogWarning("Couldn't read conversion job {Job}, reading it again: {Error}", id.Value, read.Error);
                continue;
            }

            job = read.Value;

            // The position is an estimate of the jobs ahead while the job is
            // queued; 1000 means 1000 or more.
            logger.LogInformation(
                "Conversion job {Job}: {Status}, queue position {Position}",
                id.Value,
                job.Status.Map(status => status.ToString()).GetValueOrDefault("unknown status"),
                job.Position.Map(position => position.ToString(CultureInfo.InvariantCulture)).GetValueOrDefault("none"));
        }
        while (job?.Status.GetValueOrDefault() is not (ConversionJobStatus.Completed or ConversionJobStatus.Failed));

        return job;
    }

    private async Task<bool> Download(ConversionJob job, CancellationToken stoppingToken)
    {
        if (job.Status == ConversionJobStatus.Failed)
        {
            logger.LogError("Conversion job {Job} failed: {Error}", job.Id.Value, job.Error.GetValueOrDefault("Occtoo didn't say why."));
            return false;
        }

        // The link is pre-signed, so a plain HttpClient can download it.
        var image = job.Image.Value;
        var path = Path.GetFullPath(Path.GetFileName(image.Filename));
        try
        {
            using var http = httpClients.CreateClient();
            await using var body = await http.GetStreamAsync(image.Url, stoppingToken);
            await using var file = File.Create(path);
            await body.CopyToAsync(file, stoppingToken);
        }
        catch (Exception exception) when (exception
            is HttpRequestException
            or IOException
            or UnauthorizedAccessException
            or TaskCanceledException { InnerException: TimeoutException })
        {
            logger.LogError(exception, "Couldn't download the converted image to {Path}", path);
            return false;
        }

        logger.LogInformation("Saved {Path} ({Size} bytes)", path, image.Size);
        return true;
    }
}
