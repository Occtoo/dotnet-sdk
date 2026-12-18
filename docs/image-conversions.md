# Image conversions

`client.ImageConversions` wraps `/v1/image-conversions` and `/v1/conversion-presets`: upload an image once, then convert it as often as you like, with parameters you pass or with one of the tenant's conversion presets. Each conversion places the original on a canvas, scaling it as the settings ask, and re-encodes it. `Convert` queues the conversion and returns a job id; read the job with `GetJob` every second or two until it's done, then download the result from its temporary link.

```csharp
ConversionPresetId preset = "web-thumbnail";
var thumbnail = new ImageConversionParameters(ImageConversionMode.Fit, ImageOutputFormat.Webp, Quality: 80)
{
    TargetSize = 400,
    AspectRatio = ImageAspectRatio.From("1:1"),
};

var finished = await client.ImageConversions.GetPreset(preset, cancellationToken)
    .OnFailureCompensate(async error => error is NotFoundError
        ? await client.ImageConversions.CreatePreset(preset, "Web thumbnail", thumbnail, cancellationToken: cancellationToken)
        : error)
    .Bind(_ => client.ImageConversions.Upload(AssetContent.FromFile("files/shoe.tif"), "shoe.tif", cancellationToken))
    .Bind(original => client.ImageConversions.Convert(original, preset, cancellationToken))
    .Bind(id => WaitForJob(id));

if (finished.IsFailure)
    logger.LogWarning("Couldn't convert shoe.tif: {Error}", finished.Error);
else if (finished.Value.Status == ConversionJobStatus.Failed)
    logger.LogWarning("The conversion failed: {Error}", finished.Value.Error.GetValueOrDefault());
else
{
    var image = finished.Value.Image.Value;
    using var http = new HttpClient();
    await using var body = await http.GetStreamAsync(image.Url, cancellationToken);
    await using var file = File.Create(Path.GetFileName(image.Filename));
    await body.CopyToAsync(file, cancellationToken);
}

async Task<Result<ConversionJob, OcctooError>> WaitForJob(ConversionJobId id)
{
    ConversionJob? job = null;
    do
    {
        await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);

        var read = await client.ImageConversions.GetJob(id, cancellationToken);
        if (read.IsFailure)
        {
            if (read.Error is not TransientError)
                return read.Error;
            continue;
        }

        job = read.Value;
        logger.LogInformation("Job {Job}: {Status}, queue position {Position}", id, job.Status, job.Position);
    }
    while (job?.Status.GetValueOrDefault() is not (ConversionJobStatus.Completed or ConversionJobStatus.Failed));

    return job;
}
```

Each pass waits a second, reads the job with `GetJob`, and logs its status and queue position. The wait ends when the job is `Completed` or `Failed`, or when a read fails with anything other than a `TransientError`, since reading again won't fix that. Cancel `cancellationToken` to stop a wait that never finishes. The download link is pre-signed, so a plain `HttpClient` can download it without an Occtoo credential.

Runnable: [`examples/Occtoo.Sdk.Examples.ImageConversions`](../examples/Occtoo.Sdk.Examples.ImageConversions).

The example needs a credential with `read:media` for `GetPreset` and `write:media` for `CreatePreset`, `Upload`, `Convert` and `GetJob`; see [authentication.md](authentication.md).

## Upload

`Upload` takes the image's bytes as an `AssetContent`, the same type asset uploads use (a file, a buffer, a stream or a delegate; see [assets.md](assets.md)), and its filename as an `AssetFilename`. It:

1. works out the content's length, and fails with a `ValidationError` before any call if it can't;
2. asks Occtoo for an upload link, which lasts 1 hour and comes with `maxFileSize`, the largest original Occtoo accepts;
3. fails with a `ValidationError` naming both numbers if the content is `maxFileSize` bytes or more, before any bytes are sent;
4. sends the bytes straight to object storage (Cloudflare R2) with a single `PUT` against the signed link, with no Occtoo credential;
5. returns the `ImageConversionId` to convert with.

The transfer isn't retried.

## Convert

`Convert` takes the id and either an `ImageConversionParameters` or the id of one of your [presets](#presets), queues the conversion and returns its `ConversionJobId`. Read the result with [`GetJob`](#read-the-result). Every call queues a new conversion with its own output, even with the same parameters.

```csharp
var large = new ImageConversionParameters(ImageConversionMode.FillBackground, ImageOutputFormat.Jpg, Quality: 90)
{
    TargetSize = 2000,
    AspectRatio = ImageAspectRatio.From("4:3"),
    PaddingPercent = 5,
    Background = ImageBackground.From("FFFFFF"),
};

var trimmed = new ImageConversionParameters(ImageConversionMode.Fit, ImageOutputFormat.Jpg, Quality: 90)
{
    TargetSize = 4000,
    Trim = true,
    MinimumSize = 1200,
};

var withParameters = await client.ImageConversions.Convert(id, large);
var withTrim = await client.ImageConversions.Convert(id, trimmed);
var withPreset = await client.ImageConversions.Convert(id, "web-thumbnail");
```

`Convert` fails right away when it can't queue the conversion or when Occtoo fails while queuing it: the credential is refused or lacks the scope, a parameter or the preset is refused, the original is 32 MiB or more, there's no original under the id or, with a preset, no preset under its id, or Occtoo returns a server error or times out (a call that fails this way isn't resent and may still have queued a conversion). See [What can go wrong](#what-can-go-wrong). An original Occtoo can't convert fails the job instead.

| Parameter | Rule |
|---|---|
| `Mode` | `Fit`, `FillBackground`, `Crop` or `Auto` (below) |
| `OutputFormat` | `Jpg`, `Png` or `Webp` |
| `Quality` | The encoding quality, 1 to 100. A PNG at 100 is lossless. Below 100 a PNG is reduced to at most 256 colors |
| `TargetSize` | Optional. The canvas's longer side in pixels, 1 to 8000; the shorter side follows `AspectRatio`. Left out, the image isn't scaled. Required with `Crop` and `Auto` |
| `AspectRatio` | The canvas's shape as `width:height`, each side a whole number from 1 to 100 without leading zeros, such as `4:3`. Required with `FillBackground`, `Crop` and `Auto`. Optional with `Fit`, where it's `1:1` when left out (a preset reads it back as `1:1`) and has no effect without `TargetSize` |
| `PaddingPercent` | The padding on each side as a percentage of the image's longer side, 0 to 100. Required with `FillBackground`, not allowed with any other mode |
| `Background` | Optional. The color of the area added around the image and behind transparent areas, six hex digits in either case without `#`, such as `FFFFFF`. Left out, `FillBackground` fills the added area with the image's own background: transparent if the image has transparency, otherwise the color of its top-left pixel. A JPEG of an image with transparency is flattened onto white |
| `Enlarge` | Whether an original smaller than the canvas is scaled up. Needs `TargetSize`. False by default |
| `Trim` | Whether the image is trimmed. An image with transparency loses the fully transparent rows and columns at its edges; any other image loses the edge rows and columns whose pixels all exactly match its top-left pixel. `Fit` trims after scaling, the other modes before, so the canvas, the scale and the padding follow the trimmed image. False by default |
| `MinimumSize` | Optional. The smallest shorter side the converted image may have, in pixels, 1 to 8000. When it would be smaller, the job fails. With `TargetSize`, at most the canvas's shorter side. Not allowed with `FillBackground` together with `TargetSize`, nor with `Crop` together with `Enlarge` |
| `Metadata` | Which metadata of the original the converted image keeps. `Copyright`, the default, keeps only the copyright and author fields of EXIF and XMP, and those of IPTC in a JPEG. `None` keeps none |
| `ColorProfile` | Which color profile the converted image embeds. `None`, the default, embeds none, and software that reads the image treats it as sRGB. `Srgb` embeds an sRGB ICC profile, also with `Metadata` `None` |

An original smaller than the canvas is scaled up only with `Enlarge`. The modes:

- `Fit` scales the image to fit inside the canvas, keeping its proportions. One or both sides can come out shorter than the canvas. Without `TargetSize`, the image keeps its own size.
- `FillBackground` scales the image to fit inside the canvas with its padding around it, then fills the rest with the background. The result is exactly the canvas size. Without `TargetSize`, the image keeps its own size and the canvas is the smallest one of the aspect ratio that holds it and its padding.
- `Crop` scales the image to cover the canvas and crops what overflows, keeping the center. Without `Enlarge`, an image that doesn't cover the canvas isn't scaled: the output is the largest area of the canvas's shape that fits in it, cut from the center, so it's smaller than the canvas.
- `Auto` crops when the image and the canvas have the same orientation, and fits otherwise. Without `Enlarge`, an image that's cropped and doesn't cover the canvas comes out smaller than the canvas, in the canvas's shape.

The converted image is always 8-bit sRGB, whatever `ColorProfile` embeds.

`ImageAspectRatio` and `ImageBackground` are value objects: `From` throws a `ValueObjectValidationException` for a malformed value and `TryFrom` reports it. `AspectRatio` and `Background` are `Maybe` values, so assign `ImageAspectRatio.From("4:3")` and `ImageBackground.From("FFFFFF")`. Occtoo checks the ranges and the rules between settings, and refuses a broken one with a `ValidationError` keyed by the parameter, such as `Parameters.MinimumSize`.

## Read the result

`GetJob` takes the `ConversionJobId` that `Convert` returned, and returns a `ConversionJob`:

| Field | What it holds |
|---|---|
| `Id` | The job's id |
| `Status` | Where the conversion stands, a `Maybe<ConversionJobStatus>` (below) |
| `Position` | While the job is `Queued`: roughly how many conversions are ahead of it, 0 meaning it's next. It's an estimate, 1000 means 1000 or more, and it can be absent even while queued. A `Maybe<int>` |
| `QueuedAt` | When the job joined the queue, in UTC. After a failed attempt that Occtoo retries, it's when the job rejoins the queue, about a minute after the failure |
| `Image` | Once the job is `Completed`: a `ConvertedImage` with the download `Url`, its `ExpiresAt`, the `Filename`, the `ContentType` and the `Size` in bytes |
| `Error` | Once the job is `Failed`: Occtoo's message saying why, such as an original it can't convert |

The statuses:

- `Queued`: the conversion is waiting to run. A running job can go back to `Queued` when Occtoo retries it.
- `Running`: the conversion is running.
- `Completed`: the conversion finished and `Image` is ready to download. This is final.
- `Failed`: the conversion failed and won't be retried. This is final.

Read the job every second or two until it's `Completed` or `Failed`. How long that takes depends on how much Occtoo is converting at the time. A failed conversion is still a successful read: `GetJob` succeeds with `Status` `Failed` and the message in `Error`. A failed `Result` means the read itself failed.

Every read of a completed job returns a new download link that lasts an hour, so read the job again when a link has expired. A job stays readable for at least a day after it finishes. Once Occtoo no longer keeps the result, or when no job has the id, `GetJob` fails with a `NotFoundError`.

`Status` is read like every enum in the SDK: a status this SDK version doesn't know reads as absent, as on [asset states](assets.md#reading-state-afterwards). `Image` and `Error` are still filled in when Occtoo sends them.

## Presets

A preset is a named set of `ImageConversionParameters` stored in your tenant. `client.ImageConversions` lists, reads, creates, replaces and deletes them, and `Convert` takes a preset's id in place of the parameters (see [Convert](#convert)).

```csharp
await client.ImageConversions.CreatePreset("web-thumbnail", "Web thumbnail", thumbnail, "Square thumbnails for product lists")
    .Ensure(
        preset => preset.Parameters.HasValue,
        new UnexpectedError("The preset uses a mode, output format, metadata or color profile this SDK version doesn't know."))
    .Bind(preset => client.ImageConversions.UpdatePreset(
        preset.Id, preset.DisplayName, preset.Parameters.Value with { Quality = 90 }, preset.Description))
    .Tap(preset => logger.LogInformation("Preset {Id} is at version {Version}", preset.Id, preset.Version))
    .TapError(error => logger.LogWarning("Preset change failed: {Error}", error));

var page = await client.ImageConversions.ListPresets(new PageRequest { Limit = 100 });
```

| Call | What it does |
|---|---|
| `ListPresets(page)` | Reads one page of presets, ordered by id. Follow `Next` while `HasMore` is true |
| `GetPreset(id)` | Reads one preset |
| `CreatePreset(id, displayName, parameters, description)` | Creates a preset and returns it. The description is optional |
| `UpdatePreset(id, displayName, parameters, description)` | Replaces the display name, the parameters and the description together, and returns the preset |
| `DeletePreset(id)` | Deletes a preset. Deleting one that doesn't exist succeeds |

A `ConversionPreset` carries its `Id`, `DisplayName`, `Description`, `Parameters`, `Version`, `CreatedAt` and `UpdatedAt`. `Version` goes up when the parameters change. `Description` is a `Maybe<string>`, absent when the preset has none. `Parameters` is a `Maybe<ImageConversionParameters>`: it's absent when Occtoo returns a mode, output format, metadata or color profile this SDK version doesn't know.

`UpdatePreset` replaces the description too. To keep it, pass `preset.Description`, as the example above does.

The rules for the inputs, checked by the value objects before any call:

- `ConversionPresetId`: a lower-case letter, then lower-case letters, digits, `_` or `-`, at most 64 characters, such as `web-thumbnail`. It can't change once the preset exists.
- `ConversionPresetDisplayName`: 2 to 50 printable ASCII characters, not starting or ending with a space. Occtoo never trims a name.

Both take a string literal directly. The parameters follow the same rules as for `Convert`.

The description is optional and isn't checked before the call. Occtoo trims it and allows at most 500 characters; an empty or whitespace-only description is stored as none.

A card definition can use a preset. While one does, `DeletePreset` fails with a `ConflictError`. If a change made at the same time interferes with the delete, it fails with a `NotFoundError`. `GetPreset` tells you whether the preset is still there.

Reading presets needs `read:media`; creating, updating and deleting them needs `write:media`.

## Lifetimes

- The upload link lasts 1 hour.
- Each download link lasts 1 hour. Every `GetJob` of a completed job returns a new one.
- A job stays readable for at least a day after it finishes.
- You can convert the original any number of times until Occtoo deletes it, a day after the upload.

## What can go wrong

| Failure | Error |
|---|---|
| The content's length is unknown, or the content is too large | `ValidationError`, before any bytes are sent |
| A parameter breaks a rule, the mode requires one that's left out, or two settings can't be combined | `ValidationError`, with `Failures` keyed by the parameter, such as `Parameters.TargetSize`, `Parameters.AspectRatio`, `Parameters.PaddingPercent`, `Parameters.Quality`, `Parameters.MinimumSize` or `Parameters.Enlarge` |
| The original is 32 MiB or more, on `Convert`; or the filename is refused, on `Upload` | `ValidationError`, without `Failures` |
| No original under the id: unknown, not uploaded yet, or already deleted; or, converting with a preset, no preset under its id. The error doesn't say which | `NotFoundError` |
| On `GetJob`, there's no job under the id, or the job's result is no longer kept | `NotFoundError` |
| The conversion failed, for example because the original isn't an image Occtoo can convert, or the result would be smaller than `MinimumSize` | No error: `GetJob` succeeds with `Status` `Failed` and Occtoo's message in `Error` |
| The credential is refused, or lacks `write:media`, which `Upload`, `Convert` and `GetJob` need | `AuthenticationError`, `ForbiddenError` |
| Occtoo failed | `ServerError` |
| Storage refused the bytes | As for an asset transfer: an expired upload link is an `AuthenticationError`, and the message carries storage's error code and `cf-ray` id |
| A preset's id, display name, description or parameter breaks a rule | `ValidationError`, with `Failures` keyed `Id`, `DisplayName`, `Description` or `Parameters.TargetSize` and the like |
| A page limit outside 1 to 200, or a cursor Occtoo refuses | `ValidationError`; a refused cursor is keyed `after` |
| No preset under the id, on `GetPreset` or `UpdatePreset`; on `DeletePreset`, a change made at the same time interfered with the delete (check with `GetPreset`) | `NotFoundError` |
| `CreatePreset` with an id that already exists, or `DeletePreset` while a card definition uses the preset | `ConflictError` |
| The credential lacks `read:media` to read presets, or `write:media` to change them | `ForbiddenError` |

The SDK doesn't resend the create request or `Convert` after a `5xx` or a timeout. Such a `Convert` may still have queued a conversion, and calling it again queues another. See [errors.md](errors.md).
