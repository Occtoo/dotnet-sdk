using CSharpFunctionalExtensions;
using Occtoo.Applications;
using Occtoo.Assets;
using Occtoo.Authentication;
using Occtoo.Cards;
using Occtoo.Destinations;
using Occtoo.Events;
using Occtoo.Http;
using Occtoo.Http.Internal;
using Occtoo.ImageConversions;
using Occtoo.Languages;
using Occtoo.Logging;
using Occtoo.ManagedTags;
using Occtoo.Selections;
using Occtoo.Sources;

namespace Occtoo;

/// <summary>
/// The entry point to the Occtoo APIs.
/// </summary>
/// <remarks>
/// <para>
/// The client is thread-safe and meant to be long-lived: create one per Occtoo
/// environment and share it. Creating one per operation defeats token caching and
/// exhausts connections.
/// </para>
/// <para>
/// Expected failures are returned, not thrown — every operation returns
/// <c>Result&lt;T, OcctooError&gt;</c>. Exceptions are reserved for construction
/// mistakes (invalid options, dependency-injection wiring), cancellation, and
/// genuinely unexpected conditions.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// using var client = new OcctooClient(new OcctooClientOptions
/// {
///     Credential = OcctooCredential.ClientCredentials(authority, clientSecret),
/// });
///
/// await client.Sources.IngestEntries(sourceId, entries)
///     .Tap(receipt => logger.LogInformation("accepted {Id}", receipt.CorrelationId.Value))
///     .TapError(error => logger.LogWarning("rejected: {Error}", error));
/// </code>
/// </example>
public sealed class OcctooClient : IDisposable
{
    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;

    // Uploads get their own transport, built on first use.
    private readonly Lazy<HttpClient> _uploadHttpClient;
    private readonly bool _ownsUploadHttpClient;

    /// <summary>
    /// Creates a client that owns its <see cref="HttpClient"/>.
    /// </summary>
    /// <param name="options">How to reach and authenticate against Occtoo.</param>
    /// <exception cref="InvalidOperationException"><paramref name="options"/> is incomplete.</exception>
    public OcctooClient(OcctooClientOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();

        Options = options;
        Credential = options.Credential;
        AdoptCredentialLogger(options);

        var httpLogger = options.LoggerFactory.CreateLogger(OcctooLogCategories.Http);

        // A bounded connection lifetime makes the long-lived client notice DNS
        // changes (failover, IP rotation) — the recovery IHttpClientFactory
        // gives the DI path through handler rotation.
        var transport = new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        };

        // Authentication outermost, retries inside it: a request that waits out
        // several backoffs still carries a token applied by the auth handler,
        // and a 401 refresh happens once, outside the retry loop.
        var resilience = OcctooResilience.CreateHandler(options.Resilience, httpLogger);
        if (resilience is not null)
            resilience.InnerHandler = transport;

        var authentication = new OcctooAuthenticationHandler(
            options.Credential,
            options.RetryOnUnauthorized,
            httpLogger)
        {
            InnerHandler = resilience ?? (HttpMessageHandler)transport,
        };

        // The HttpClient-level timeout stays infinite: it would sever long-lived
        // event streams. OcctooTransport enforces Options.Timeout per request.
        _httpClient = new HttpClient(authentication)
        {
            BaseAddress = options.BaseAddress,
            Timeout = Timeout.InfiniteTimeSpan,
        };
        _ownsHttpClient = true;
        _ownsUploadHttpClient = options.UploadHttpClient is null;
        _uploadHttpClient = UploadTransport(options);
        Sources = CreateSources();
        Events = CreateEvents();
        Applications = CreateApplications();
        ManagedTags = CreateManagedTags();
        Assets = CreateAssets();
        ImageConversions = CreateImageConversions();
        CardDefinitions = new CardDefinitionsClient(_httpClient, Options.Timeout);
        Segments = new SegmentsClient(_httpClient, Options.Timeout);
        RelationDefinitions = new RelationDefinitionsClient(_httpClient, Options.Timeout);
        CardEntries = new CardEntriesClient(_httpClient, Options.Timeout);
        Selections = new SelectionsClient(_httpClient, Options.Timeout);
        Destinations = new DestinationsClient(_httpClient, Options.Timeout);
        Languages = new LanguagesClient(_httpClient, Options.Timeout);
    }

    /// <summary>
    /// Creates a client over an <see cref="HttpClient"/> the caller owns —
    /// typically one from <see cref="IHttpClientFactory"/>.
    /// </summary>
    /// <param name="httpClient">
    /// The client to send requests with. Its <see cref="HttpClient.BaseAddress"/>
    /// is set from <paramref name="options"/> when it has none, and its pipeline
    /// must already include an <see cref="OcctooAuthenticationHandler"/> — the
    /// SDK does not add one, because it cannot modify a handler chain it did not
    /// build. <see cref="Occtoo.DependencyInjection.OcctooServiceCollectionExtensions.AddOcctooClient"/>
    /// wires this up correctly.
    /// </param>
    /// <param name="options">
    /// How to reach and authenticate against Occtoo. Asset and image uploads go
    /// through <see cref="OcctooClientOptions.UploadHttpClient"/>.
    /// </param>
    /// <exception cref="InvalidOperationException"><paramref name="options"/> is incomplete.</exception>
    public OcctooClient(HttpClient httpClient, OcctooClientOptions options)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();

        if (ReferenceEquals(httpClient, options.UploadHttpClient))
        {
            throw new InvalidOperationException(
                $"{nameof(OcctooClientOptions.UploadHttpClient)} must not be the client Occtoo is called with: "
                + "uploads go to object storage and must carry no Occtoo credential.");
        }

        Options = options;
        Credential = options.Credential;
        AdoptCredentialLogger(options);

        httpClient.BaseAddress ??= options.BaseAddress;
        _httpClient = httpClient;
        _ownsHttpClient = false;
        _ownsUploadHttpClient = options.UploadHttpClient is null;
        _uploadHttpClient = UploadTransport(options);
        Sources = CreateSources();
        Events = CreateEvents();
        Applications = CreateApplications();
        ManagedTags = CreateManagedTags();
        Assets = CreateAssets();
        ImageConversions = CreateImageConversions();
        CardDefinitions = new CardDefinitionsClient(_httpClient, Options.Timeout);
        Segments = new SegmentsClient(_httpClient, Options.Timeout);
        RelationDefinitions = new RelationDefinitionsClient(_httpClient, Options.Timeout);
        CardEntries = new CardEntriesClient(_httpClient, Options.Timeout);
        Selections = new SelectionsClient(_httpClient, Options.Timeout);
        Destinations = new DestinationsClient(_httpClient, Options.Timeout);
        Languages = new LanguagesClient(_httpClient, Options.Timeout);
    }

    private SourcesClient CreateSources() => new(
        _httpClient,
        Options.LoggerFactory.CreateLogger(OcctooLogCategories.Sources),
        Options.Timeout);

    private EventsClient CreateEvents() => new(
        _httpClient,
        Options.LoggerFactory.CreateLogger(OcctooLogCategories.Events),
        Options.Timeout);

    private ApplicationsClient CreateApplications() => new(
        _httpClient,
        Options.LoggerFactory.CreateLogger(OcctooLogCategories.Applications),
        Options.Timeout);

    private ManagedTagsClient CreateManagedTags() => new(
        _httpClient,
        Options.LoggerFactory.CreateLogger(OcctooLogCategories.ManagedTags),
        Options.Timeout);

    private AssetsClient CreateAssets() => new(
        _httpClient,
        _uploadHttpClient,
        Options.LoggerFactory.CreateLogger(OcctooLogCategories.Assets),
        Options.Timeout);

    private ImageConversionsClient CreateImageConversions() => new(
        _httpClient,
        _uploadHttpClient,
        Options.Timeout);

    private static Lazy<HttpClient> UploadTransport(OcctooClientOptions options) =>
        options.UploadHttpClient is { } supplied
            ? new Lazy<HttpClient>(supplied)
            : new Lazy<HttpClient>(() =>
                new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(2) })
                {
                    Timeout = Timeout.InfiniteTimeSpan,
                });

    private static void AdoptCredentialLogger(OcctooClientOptions options)
    {
        // The credential is built before any client exists, so the first client
        // to use it hands it the logger. Idempotent: later adoptions are no-ops.
        if (options.Credential is OcctooTokenCredential tokenCredential)
            tokenCredential.UseLogger(options.LoggerFactory);
    }

    /// <summary>The Occtoo API this client talks to.</summary>
    public Uri BaseAddress => _httpClient.BaseAddress ?? Options.BaseAddress;

    /// <summary>The credential this client authenticates with.</summary>
    public IOcctooCredential Credential { get; }

    /// <summary>The options the client was created with.</summary>
    public OcctooClientOptions Options { get; }

    /// <summary>
    /// The Sources feature — typed ingest of entries into sources.
    /// </summary>
    public SourcesClient Sources { get; }

    /// <summary>
    /// The Events feature — consuming tenant-scoped events by pull or live
    /// stream.
    /// </summary>
    public EventsClient Events { get; }

    /// <summary>
    /// The Applications feature — the tenant's machine-to-machine
    /// applications and their grants.
    /// </summary>
    public ApplicationsClient Applications { get; }

    /// <summary>
    /// The Managed tags feature — the tenant's managed tags and their values.
    /// </summary>
    public ManagedTagsClient ManagedTags { get; }

    /// <summary>
    /// The Assets feature — uploading files into a Media data source.
    /// </summary>
    public AssetsClient Assets { get; }

    /// <summary>
    /// Image conversions: upload an image once and convert it on demand.
    /// </summary>
    public ImageConversionsClient ImageConversions { get; }

    /// <summary>Card definitions — how source entries become cards — and their exports.</summary>
    public CardDefinitionsClient CardDefinitions { get; }

    /// <summary>Segments — named sets of cards of a card definition.</summary>
    public SegmentsClient Segments { get; }

    /// <summary>Relation definitions — links between the cards of two card definitions.</summary>
    public RelationDefinitionsClient RelationDefinitions { get; }

    /// <summary>Card entry search — the cards of a card definition and their related cards.</summary>
    public CardEntriesClient CardEntries { get; }

    /// <summary>Selections — named descriptions of what to read from a card definition — and their entries.</summary>
    public SelectionsClient Selections { get; }

    /// <summary>Destinations — the APIs that publish cards — with their versions and endpoints.</summary>
    public DestinationsClient Destinations { get; }

    /// <summary>The tenant's languages and its default language.</summary>
    public LanguagesClient Languages { get; }

    /// <summary>
    /// Establishes the credential without calling an API, so a misconfigured
    /// secret surfaces at startup rather than on the first real request.
    /// </summary>
    /// <param name="cancellationToken">Cancels the acquisition.</param>
    /// <returns>
    /// The token that was acquired — or nothing, for credentials that involve no
    /// token exchange (an API key, for instance, which cannot be checked without
    /// calling an API). Failure carries the <see cref="OcctooError"/> that
    /// explains the rejection.
    /// </returns>
    /// <remarks>
    /// Interactive credentials prompt the user here, which makes this the natural
    /// place for a CLI to sign in.
    /// </remarks>
    public async Task<Result<Maybe<AccessToken>, OcctooError>> Authenticate(
        CancellationToken cancellationToken = default)
    {
        if (Credential is not OcctooTokenCredential tokenCredential)
            return Maybe<AccessToken>.None;

        var token = await tokenCredential.GetToken(cancellationToken).ConfigureAwait(false);
        return token.Map(Maybe.From);
    }

    /// <summary>
    /// The authenticated transport the feature clients are built on.
    /// </summary>
    internal HttpClient HttpClient => _httpClient;

    /// <summary>
    /// The unauthenticated transport asset and image uploads use, built on
    /// first use.
    /// </summary>
    internal HttpClient UploadHttpClient => _uploadHttpClient.Value;

    /// <summary>Disposes the <see cref="HttpClient"/>s this client created.</summary>
    public void Dispose()
    {
        if (_ownsHttpClient)
            _httpClient.Dispose();

        if (_ownsUploadHttpClient && _uploadHttpClient.IsValueCreated)
            _uploadHttpClient.Value.Dispose();
    }
}
