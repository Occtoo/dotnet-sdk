using CSharpFunctionalExtensions;

namespace Occtoo.ImageConversions;

/// <summary>Where a queued conversion stands.</summary>
public enum ConversionJobStatus
{
    /// <summary>
    /// The conversion is waiting to run, either for the first time or again
    /// after Occtoo retries it.
    /// </summary>
    Queued,

    /// <summary>The conversion is running.</summary>
    Running,

    /// <summary>The conversion finished and the converted image is ready to download.</summary>
    Completed,

    /// <summary>The conversion failed and won't be retried.</summary>
    Failed,
}

/// <summary>
/// What Occtoo knows about one queued conversion.
/// </summary>
/// <remarks>
/// Only a <see cref="ConversionJobStatus.Completed"/> job carries an image,
/// and only a <see cref="ConversionJobStatus.Failed"/> job carries an error.
/// A status this SDK version doesn't know reads as absent; the image and the
/// error are still filled in when Occtoo sends them. The position is an
/// estimate and can be absent, even while the job is queued.
/// </remarks>
/// <param name="Id">The job's id.</param>
/// <param name="Status">Where the conversion stands.</param>
/// <param name="Position">
/// About how many conversions are queued ahead of this one; 0 means it's
/// next. Set only while the job is queued, and can be absent even then. It's
/// an estimate. 1000 means 1000 or more.
/// </param>
/// <param name="QueuedAt">
/// When the job joined the queue, in UTC. After a failed attempt that Occtoo
/// retries, it's when the job rejoins the queue, about a minute after the
/// failure.
/// </param>
/// <param name="Image">The converted image, once the conversion completed.</param>
/// <param name="Error">Why the conversion failed, once it failed.</param>
public sealed record ConversionJob(
    ConversionJobId Id,
    Maybe<ConversionJobStatus> Status,
    Maybe<int> Position,
    DateTimeOffset QueuedAt,
    Maybe<ConvertedImage> Image,
    Maybe<string> Error);
