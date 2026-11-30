namespace Occtoo.Sdk.Examples.ImageConversions;

/// <summary>
/// The <c>"Occtoo"</c> section of <c>appsettings.json</c>. Pass the secret in
/// from outside: <c>Occtoo__ClientSecret</c> in the environment, or
/// <c>--Occtoo:ClientSecret</c> on the command line.
/// </summary>
public sealed record OcctooSettings
{
    /// <summary>The machine-to-machine application's client id.</summary>
    public string ClientId { get; init; } = "";

    /// <summary>The application's client secret.</summary>
    public string ClientSecret { get; init; } = "";

    /// <summary>The tenant to convert in — the token's audience.</summary>
    public string TenantId { get; init; } = "";

    /// <summary>The conversion preset to convert with, created if it doesn't exist.</summary>
    public string PresetId { get; init; } = "sdk-example-thumbnail";

    /// <summary>The image to convert, relative to the app.</summary>
    public string Original { get; init; } = "files/disc.png";

    internal void Validate()
    {
        string[] missing =
        [
            .. string.IsNullOrWhiteSpace(ClientId) ? new[] { nameof(ClientId) } : [],
            .. string.IsNullOrWhiteSpace(ClientSecret) ? new[] { nameof(ClientSecret) } : [],
            .. string.IsNullOrWhiteSpace(TenantId) ? new[] { nameof(TenantId) } : [],
            .. string.IsNullOrWhiteSpace(PresetId) ? new[] { nameof(PresetId) } : [],
            .. string.IsNullOrWhiteSpace(Original) ? new[] { nameof(Original) } : [],
        ];

        if (missing.Length > 0)
        {
            throw new InvalidOperationException(
                $"The 'Occtoo' configuration section is missing: {string.Join(", ", missing)}. " +
                "See appsettings.json; pass the secret as Occtoo__ClientSecret or --Occtoo:ClientSecret.");
        }
    }
}
