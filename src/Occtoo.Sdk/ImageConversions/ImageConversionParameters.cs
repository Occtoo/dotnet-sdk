using CSharpFunctionalExtensions;

namespace Occtoo.ImageConversions;

/// <summary>
/// How to convert an uploaded original. The converted image is always 8-bit
/// sRGB.
/// </summary>
/// <param name="Mode">How the image is placed on the canvas.</param>
/// <param name="OutputFormat">The format of the converted image.</param>
/// <param name="Quality">
/// The encoding quality, from 1 to 100. A PNG at 100 is lossless; below 100
/// it's reduced to at most 256 colors.
/// </param>
public sealed record ImageConversionParameters(
    ImageConversionMode Mode,
    ImageOutputFormat OutputFormat,
    int Quality)
{
    /// <summary>
    /// The canvas's longer side, in pixels, from 1 to 8000. The shorter side
    /// follows <see cref="AspectRatio"/>. Left out, the image isn't scaled.
    /// Required with <see cref="ImageConversionMode.Crop"/> and
    /// <see cref="ImageConversionMode.Auto"/>.
    /// </summary>
    public Maybe<int> TargetSize { get; init; } = Maybe<int>.None;

    /// <summary>
    /// The shape of the canvas, such as <c>ImageAspectRatio.From("4:3")</c>.
    /// Required with <see cref="ImageConversionMode.FillBackground"/>,
    /// <see cref="ImageConversionMode.Crop"/> and
    /// <see cref="ImageConversionMode.Auto"/>. Optional with
    /// <see cref="ImageConversionMode.Fit"/>, where it's <c>1:1</c> when left
    /// out and a preset reads it back as <c>1:1</c>. It has no effect on a
    /// <see cref="ImageConversionMode.Fit"/> without <see cref="TargetSize"/>.
    /// </summary>
    public Maybe<ImageAspectRatio> AspectRatio { get; init; } = Maybe<ImageAspectRatio>.None;

    /// <summary>
    /// The padding on each side, as a percentage of the image's longer side,
    /// from 0 to 100. Required with <see cref="ImageConversionMode.FillBackground"/>
    /// and not allowed with any other mode.
    /// </summary>
    public Maybe<int> PaddingPercent { get; init; } = Maybe<int>.None;

    /// <summary>
    /// The color of the area added around the image and behind transparent
    /// areas, such as <c>ImageBackground.From("FFFFFF")</c>. Left out,
    /// <see cref="ImageConversionMode.FillBackground"/> fills the added area
    /// with the image's own background: transparent if the image has
    /// transparency, otherwise the color of its top-left pixel. A JPEG of an
    /// image with transparency is flattened onto white.
    /// </summary>
    public Maybe<ImageBackground> Background { get; init; } = Maybe<ImageBackground>.None;

    /// <summary>
    /// Whether an original smaller than the canvas is scaled up. Needs
    /// <see cref="TargetSize"/>. When false, it's never scaled up, and where
    /// it's cropped the output keeps the canvas's shape and is smaller than
    /// the canvas. False by default.
    /// </summary>
    public bool Enlarge { get; init; }

    /// <summary>
    /// Whether the image is trimmed. An image with transparency loses the
    /// fully transparent rows and columns at its edges; any other image loses
    /// the edge rows and columns whose pixels all exactly match its top-left
    /// pixel. <see cref="ImageConversionMode.Fit"/> trims after scaling, the
    /// other modes before, so the canvas, the scale and the padding follow the
    /// trimmed image. False by default.
    /// </summary>
    public bool Trim { get; init; }

    /// <summary>
    /// The shorter side, in pixels, the converted image must at least have,
    /// from 1 to 8000. The conversion fails when it would be smaller. Not
    /// allowed with <see cref="ImageConversionMode.FillBackground"/> and a
    /// <see cref="TargetSize"/>, nor with <see cref="ImageConversionMode.Crop"/>
    /// and <see cref="Enlarge"/>. With a <see cref="TargetSize"/>, at most the
    /// canvas's shorter side. Left out, the size isn't checked.
    /// </summary>
    public Maybe<int> MinimumSize { get; init; } = Maybe<int>.None;

    /// <summary>
    /// Which metadata of the original the converted image keeps.
    /// <see cref="ImageMetadata.Copyright"/> by default.
    /// </summary>
    public ImageMetadata Metadata { get; init; }

    /// <summary>
    /// Which color profile the converted image embeds. The pixels are sRGB
    /// either way. <see cref="ImageColorProfile.None"/> by default.
    /// </summary>
    public ImageColorProfile ColorProfile { get; init; }
}

/// <summary>
/// How the image is placed on the canvas. An original smaller than the canvas
/// is scaled up only with <see cref="ImageConversionParameters.Enlarge"/>.
/// </summary>
public enum ImageConversionMode
{
    /// <summary>
    /// Scales the image to fit inside the canvas, keeping its proportions. One
    /// or both sides can come out shorter than the canvas. Without
    /// <see cref="ImageConversionParameters.TargetSize"/>, the image keeps its
    /// own size.
    /// </summary>
    Fit,

    /// <summary>
    /// Scales the image to fit inside the canvas with its padding around it,
    /// then fills the rest of the canvas with the background. The result is
    /// exactly the canvas size. Without
    /// <see cref="ImageConversionParameters.TargetSize"/>, the image keeps its
    /// own size and the canvas is the smallest one of the aspect ratio that
    /// holds it and its padding. Requires
    /// <see cref="ImageConversionParameters.AspectRatio"/> and
    /// <see cref="ImageConversionParameters.PaddingPercent"/>.
    /// </summary>
    FillBackground,

    /// <summary>
    /// Scales the image to cover the whole canvas and crops what overflows,
    /// keeping the center. Without
    /// <see cref="ImageConversionParameters.Enlarge"/>, an image that doesn't
    /// cover the canvas isn't scaled: the output is the largest area of the
    /// canvas's shape that fits in it, cut from the center, so it's smaller
    /// than the canvas. Requires
    /// <see cref="ImageConversionParameters.TargetSize"/> and
    /// <see cref="ImageConversionParameters.AspectRatio"/>.
    /// </summary>
    Crop,

    /// <summary>
    /// Crops when the image and the canvas have the same orientation, and fits
    /// otherwise. Without <see cref="ImageConversionParameters.Enlarge"/>, an
    /// image that's cropped and doesn't cover the canvas comes out smaller
    /// than the canvas, in the canvas's shape. Requires
    /// <see cref="ImageConversionParameters.TargetSize"/> and
    /// <see cref="ImageConversionParameters.AspectRatio"/>.
    /// </summary>
    Auto,
}

/// <summary>Which metadata of the original the converted image keeps.</summary>
public enum ImageMetadata
{
    /// <summary>
    /// Keeps only the copyright and author fields of EXIF and XMP, and those
    /// of IPTC in a JPEG.
    /// </summary>
    Copyright,

    /// <summary>Keeps no metadata.</summary>
    None,
}

/// <summary>
/// Which color profile the converted image embeds. The pixels are sRGB either
/// way.
/// </summary>
public enum ImageColorProfile
{
    /// <summary>
    /// Embeds no color profile. Software that reads the image treats it as
    /// sRGB.
    /// </summary>
    None,

    /// <summary>
    /// Embeds an sRGB ICC profile, also with
    /// <see cref="ImageMetadata.None"/>.
    /// </summary>
    Srgb,
}

/// <summary>The format of the converted image.</summary>
public enum ImageOutputFormat
{
    Jpg,
    Png,
    Webp,
}
