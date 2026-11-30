// A worker service that converts one image the way a customer would:
//
//   1. initialization — the "Occtoo" section of appsettings.json and
//                       AddOcctooClient, below
//   2. the preset     — get the conversion preset, or create it
//   3. upload         — upload the original
//   4. convert        — queue a conversion with the preset
//   5. wait           — read the job until it completes or fails
//   6. download       — save the converted image in the current directory
//
// The worker runs once and stops. Fill in the placeholders in
// appsettings.json, pass the secret as Occtoo__ClientSecret or
// --Occtoo:ClientSecret, and `dotnet run`.

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Occtoo;
using Occtoo.Authentication;
using Occtoo.DependencyInjection;
using Occtoo.Sdk.Examples.ImageConversions;

var builder = Host.CreateApplicationBuilder(args);

// Bind the "Occtoo" section and fail fast when it's incomplete.
var settings = builder.Configuration.GetSection("Occtoo").Get<OcctooSettings>() ?? new OcctooSettings();
settings.Validate();
builder.Services.AddSingleton(settings);

builder.Services.AddOcctooClient(options => options with
{
    Credential = OcctooCredential.ClientCredentials(
        new OcctooAuthorityOptions
        {
            ClientId = ClientId.From(settings.ClientId),
            Audience = Audience.From(settings.TenantId),

            // Uploading, converting, reading the job and creating a preset need
            // write:media; reading a preset needs read:media.
            Scopes = [OcctooScopes.WriteMedia, OcctooScopes.ReadMedia],
        },
        ClientSecret.From(settings.ClientSecret)),
});

// Downloads the converted image, without an Occtoo credential.
builder.Services.AddHttpClient();

builder.Services.AddHostedService<ConversionWorker>();

await builder.Build().RunAsync();
