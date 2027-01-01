using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Occtoo.Applications;
using Occtoo.Assets;
using Occtoo.Authentication;
using Occtoo.DependencyInjection;
using Occtoo.Events;
using Occtoo.Selections;
using Occtoo.Sources;
using Shouldly;
using Xunit;

namespace Occtoo.Sdk.Tests.Common.Http;

public class ResilienceTests
{
    private const string AcceptedBody = """
        {
          "correlationId": "83b538a7-df7c-4cf4-b988-cd3b71c4cd90",
          "sourceId": "products",
          "acceptedAt": "2026-08-13T10:15:30Z",
          "acceptedEntryCount": 1,
          "newPropertiesFound": []
        }
        """;

    private static readonly OcctooResilienceOptions FastRetries = new()
    {
        MaxRetryAttempts = 3,
        BaseDelay = TimeSpan.FromMilliseconds(1),
        UseJitter = false,
    };

    private static OcctooClient Client(StubHandler handler, OcctooResilienceOptions resilience)
    {
        var options = new OcctooClientOptions
        {
            Credential = OcctooCredential.ApiKey(ApiKey.From("key-1")),
            Resilience = resilience,
        };

        // The DI path builds the documented pipeline (auth outermost, retries
        // inside); using it here means these tests cover that wiring too.
        var services = new ServiceCollection();
        services.AddOcctooClient(_ => options);
        services
            .AddHttpClient(OcctooServiceCollectionExtensions.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => handler);

        return services.BuildServiceProvider().GetRequiredService<OcctooClient>();
    }

    private static SourceEntry Entry() => SourceEntry.WithId("sku-1").WithText("name", "chair").Build();

    [Fact]
    public async Task A_throttled_request_waits_out_retry_after_and_succeeds()
    {
        using var handler = new StubHandler()
            .Respond(_ =>
            {
                var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
                response.Headers.RetryAfter = new(TimeSpan.Zero);
                return response;
            })
            .Respond(HttpStatusCode.Accepted, AcceptedBody);

        using var client = Client(handler, FastRetries);

        var result = await client.Sources.IngestEntries(
            SourceId.From("products"), [Entry()], TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        handler.RequestCount.ShouldBe(2);
    }

    [Fact]
    public async Task A_server_error_is_retried_with_backoff_until_it_passes()
    {
        using var handler = new StubHandler()
            .Respond(HttpStatusCode.ServiceUnavailable, "{}")
            .Respond(HttpStatusCode.ServiceUnavailable, "{}")
            .Respond(HttpStatusCode.Accepted, AcceptedBody);

        using var client = Client(handler, FastRetries);

        var result = await client.Sources.IngestEntries(
            SourceId.From("products"), [Entry()], TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        handler.RequestCount.ShouldBe(3);
    }

    [Fact]
    public async Task Exhausted_retries_surface_the_usual_typed_error()
    {
        using var handler = new StubHandler().RespondAlways(HttpStatusCode.TooManyRequests, "{}");
        using var client = Client(handler, FastRetries);

        var result = await client.Sources.IngestEntries(
            SourceId.From("products"), [Entry()], TestContext.Current.CancellationToken);

        result.Error.ShouldBeOfType<RateLimitError>();
        // The initial attempt plus every configured retry.
        handler.RequestCount.ShouldBe(4);
    }

    [Fact]
    public async Task A_non_transient_rejection_is_not_retried()
    {
        using var handler = new StubHandler().Respond(HttpStatusCode.BadRequest, """{"title":"bad"}""");
        using var client = Client(handler, FastRetries);

        var result = await client.Sources.IngestEntries(
            SourceId.From("products"), [Entry()], TestContext.Current.CancellationToken);

        result.Error.ShouldBeOfType<ValidationError>();
        handler.RequestCount.ShouldBe(1);
    }

    [Fact]
    public async Task Disabled_resilience_means_a_single_attempt()
    {
        using var handler = new StubHandler().RespondAlways(HttpStatusCode.ServiceUnavailable, "{}");
        using var client = Client(handler, new OcctooResilienceOptions { Enabled = false });

        var result = await client.Sources.IngestEntries(
            SourceId.From("products"), [Entry()], TestContext.Current.CancellationToken);

        result.Error.ShouldBeOfType<ServerError>();
        handler.RequestCount.ShouldBe(1);
    }

    [Fact]
    public void Nonsense_retry_settings_fail_at_construction()
    {
        var options = new OcctooClientOptions
        {
            Credential = OcctooCredential.ApiKey(ApiKey.From("key-1")),
            Resilience = new OcctooResilienceOptions { MaxRetryAttempts = -1 },
        };

        Should.Throw<InvalidOperationException>(() => new OcctooClient(options));
    }

    [Fact]
    public async Task A_write_is_not_replayed_after_an_ambiguous_failure()
    {
        // A 502 may hide a committed create; replaying it would turn success into
        // a conflict and lose the one-time secret.
        using var handler = new StubHandler()
            .Respond(HttpStatusCode.BadGateway, "{}")
            .Respond(HttpStatusCode.Created, "{}");
        using var client = Client(handler, FastRetries);

        var result = await client.Applications.Create(
            CreateApplication.WithName("Catalog reader").Build(), TestContext.Current.CancellationToken);

        result.Error.ShouldBeOfType<ServerError>();
        handler.RequestCount.ShouldBe(1);
    }

    [Fact]
    public async Task A_throttled_write_is_resent_because_it_was_never_processed()
    {
        using var handler = new StubHandler()
            .Respond(_ =>
            {
                var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
                response.Headers.RetryAfter = new(TimeSpan.Zero);
                return response;
            })
            .Respond(_ => new HttpResponseMessage(HttpStatusCode.Accepted));
        using var client = Client(handler, FastRetries);

        var result = await client.Sources.Delete(SourceId.From("products"), TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        handler.RequestCount.ShouldBe(2);
    }

    [Fact]
    public async Task A_read_is_retried_after_a_server_error()
    {
        using var handler = new StubHandler()
            .Respond(HttpStatusCode.BadGateway, "{}")
            .Respond(HttpStatusCode.OK, """{ "items": [], "after": null, "totalCount": null }""");
        using var client = Client(handler, FastRetries);

        var result = await client.Sources.List(cancellationToken: TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        handler.RequestCount.ShouldBe(2);
    }

    [Fact]
    public async Task A_card_entry_search_is_replayed_because_it_changes_nothing()
    {
        using var handler = new StubHandler()
            .Respond(HttpStatusCode.BadGateway, "{}")
            .Respond(HttpStatusCode.OK, """{ "items": [], "after": null, "totalCount": null, "lifecycleStates": [], "facets": [] }""");
        using var client = Client(handler, FastRetries);

        var result = await client.CardEntries.Search("products", Occtoo.Cards.CardSearch.All(), TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        handler.RequestCount.ShouldBe(2);
    }

    [Fact]
    public async Task A_source_entry_search_is_replayed_because_it_changes_nothing()
    {
        using var handler = new StubHandler()
            .Respond(HttpStatusCode.BadGateway, "{}")
            .Respond(HttpStatusCode.OK, """{ "items": [], "after": null }""");
        using var client = Client(handler, FastRetries);

        var result = await client.Sources.SearchEntries("products", cancellationToken: TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        handler.RequestCount.ShouldBe(2);
    }

    [Fact]
    public async Task A_selection_entry_search_is_replayed_because_it_changes_nothing()
    {
        using var handler = new StubHandler()
            .Respond(HttpStatusCode.BadGateway, "{}")
            .Respond(HttpStatusCode.OK, """{ "revision": 1, "trackedRevision": 1, "items": [], "after": null }""");
        using var client = Client(handler, FastRetries);

        var result = await client.Selections.SearchEntries("webshopProducts", SelectionEntrySearch.All(), TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        handler.RequestCount.ShouldBe(2);
    }

    [Fact]
    public async Task A_durable_consumer_pull_is_replayed_because_it_resumes_the_workers_own_lease()
    {
        using var handler = new StubHandler()
            .Respond(HttpStatusCode.BadGateway, "{}")
            .Respond(HttpStatusCode.OK, """
                { "leaseId": "0199a0c4-3c5e-7d8f-9a1b-2c3d4e5f6a7b", "generation": 1, "attempt": 2, "events": [] }
                """);
        using var client = Client(handler, FastRetries);

        var result = await client.Events.Batch.Pull(
            EventDestinationId.From(Guid.Parse("5b0e2f4a-9c1d-4e8b-a7f3-6d2c1b0a9e8f")),
            "worker-1",
            cancellationToken: TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        handler.RequestCount.ShouldBe(2);
    }

    [Fact]
    public async Task A_batch_acknowledgement_is_replayed_because_its_generation_fences_it()
    {
        using var handler = new StubHandler()
            .Respond(HttpStatusCode.BadGateway, "{}")
            .Respond(HttpStatusCode.OK, """{ "status": "stale", "committed": "003.00000000000000184467" }""");
        using var client = Client(handler, FastRetries);

        var result = await client.Events.Batch.Acknowledge(
            new EventBatchLease(
                EventDestinationId.From(Guid.Parse("5b0e2f4a-9c1d-4e8b-a7f3-6d2c1b0a9e8f")),
                Guid.Parse("0199a0c4-3c5e-7d8f-9a1b-2c3d4e5f6a7b"),
                Generation: 0),
            EventBatchOutcome.Ok,
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        handler.RequestCount.ShouldBe(2);
    }

    [Fact]
    public async Task An_asset_initialize_is_not_replayed_after_an_ambiguous_failure()
    {
        using var handler = new StubHandler()
            .Respond(HttpStatusCode.BadGateway, "{}")
            .Respond(HttpStatusCode.OK, "{}");
        using var client = Client(handler, FastRetries);

        var result = await client.Assets.Initialize(
            SourceId.From("media"),
            [new Asset(AssetKey.From("logo"), AssetFilename.From("logo.png"))],
            cancellationToken: TestContext.Current.CancellationToken);

        result.Error.ShouldBeOfType<ServerError>();
        handler.RequestCount.ShouldBe(1);
    }

    [Fact]
    public async Task An_asset_override_is_replayed_because_it_adds_or_replaces()
    {
        using var handler = new StubHandler()
            .Respond(HttpStatusCode.BadGateway, "{}")
            .Respond(HttpStatusCode.OK, """
                {
                  "initialized": {
                    "logo": { "uploadUrl": "https://tenant.r2.cloudflarestorage.com/media/logo.png?X-Amz-Signature=abc", "expiresAt": "2099-01-01T00:00:00+00:00" }
                  },
                  "failed": {}
                }
                """);
        using var client = Client(handler, FastRetries);

        var result = await client.Assets.Override(
            SourceId.From("media"),
            [new Asset(AssetKey.From("logo"), AssetFilename.From("logo.png"))],
            cancellationToken: TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        handler.RequestCount.ShouldBe(2);
    }
}
