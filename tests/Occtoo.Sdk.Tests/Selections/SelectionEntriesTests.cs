using System.Net;
using Occtoo.Authentication;
using Occtoo.Events;
using Occtoo.Selections;
using Occtoo.Sources;
using Shouldly;
using Xunit;

namespace Occtoo.Sdk.Tests.Selections;

public class SelectionEntriesTests
{
    private const string EntriesBody = """
        {
          "revision": 2, "trackedRevision": 2,
          "items": [{
            "id": "chair-1",
            "content": {
              "properties": [
                { "id": "title", "value": "Chair", "language": "en", "lastUpdated": "2026-12-24T10:00:00+00:00" },
                { "id": "title", "value": "Stol", "language": "sv", "lastUpdated": "2026-12-24T10:00:00+00:00" },
                { "id": "price", "value": 12.5, "language": null, "lastUpdated": null },
                { "id": "onSale", "value": true, "language": null, "lastUpdated": null },
                { "id": "colors", "value": ["red", "blue"], "language": null, "lastUpdated": null },
                { "id": "releasedAt", "value": "2026-12-24T10:00:00Z", "language": null, "lastUpdated": null },
                { "id": "parentSku", "value": null, "language": null, "lastUpdated": null }
              ],
              "related": {
                "Price list": [{ "id": "low", "content": { "properties": [{ "id": "amount", "value": 10, "language": null, "lastUpdated": null }], "related": {} } }],
                "brand": []
              }
            }
          }],
          "after": "chair-1"
        }
        """;

    private static OcctooClient Client(StubHandler handler) =>
        new(new HttpClient(handler), new OcctooClientOptions { Credential = OcctooCredential.ApiKey(ApiKey.From("key-1")) });

    [Fact]
    public async Task ListEntries_types_the_values_and_nests_the_related_entries()
    {
        using var handler = new StubHandler().Respond(HttpStatusCode.OK, EntriesBody);
        using var client = Client(handler);

        var result = (await client.Selections.ListEntries("webshopProducts", cancellationToken: TestContext.Current.CancellationToken)).Value;

        result.Revision.ShouldBe(2);
        result.TrackedRevision.GetValueOrThrow().ShouldBe(2);
        result.Entries.Next.GetValueOrThrow().Value.ShouldBe("chair-1");

        var entry = result.Entries.Items.ShouldHaveSingleItem();
        entry.Id.Value.ShouldBe("chair-1");
        var content = entry.Content.GetValueOrThrow();
        content.Values.Select(value => value.Id.Value).ShouldBe(["title", "title", "price", "onSale", "colors", "releasedAt", "parentSku"]);
        content.Values[1].Value.ShouldBe(PropertyValue.Text("Stol"));
        content.Values[1].Language.GetValueOrThrow().Value.ShouldBe("sv");
        content.Values[1].LastUpdated.HasValue.ShouldBeTrue();
        content.Values[2].Value.ShouldBe(PropertyValue.Decimal(12.5m));
        content.Values[2].Language.HasNoValue.ShouldBeTrue();
        content.Values[3].Value.ShouldBe(PropertyValue.Boolean(true));
        content.Values[4].Value.ShouldBeOfType<PropertyValue.ListValue>().Items.ShouldBe(["red", "blue"]);
        content.Values[5].Value.ShouldBe(PropertyValue.Text("2026-12-24T10:00:00Z"));
        content.Values[6].Value.ShouldBe(PropertyValue.Clear);

        // The response names no property type, so a whole number is a decimal too.
        var price = content.Related["Price list"].ShouldHaveSingleItem();
        price.Id.Value.ShouldBe("low");
        price.Content.GetValueOrThrow().Values.ShouldHaveSingleItem().Value.ShouldBe(PropertyValue.Decimal(10));
        content.Related["brand"].ShouldBeEmpty();

        handler.Requests.Single().RequestUri!.AbsoluteUri.ShouldBe("https://api.occtoo.com/v1/selections/webshopProducts/entries?limit=50");
    }

    [Fact]
    public async Task ListEntries_has_more_after_an_empty_page_with_a_cursor()
    {
        using var handler = new StubHandler()
            .Respond(HttpStatusCode.OK, """{ "revision": 1, "trackedRevision": null, "items": [], "after": "m" }""")
            .Respond(HttpStatusCode.OK, """{ "revision": 1, "trackedRevision": 1, "items": [], "after": null }""");
        using var client = Client(handler);
        var ct = TestContext.Current.CancellationToken;

        var first = (await client.Selections.ListEntries("webshopProducts", new SelectionEntryListQuery { Limit = 500 }, ct)).Value;
        first.TrackedRevision.HasNoValue.ShouldBeTrue();
        first.Entries.HasMore.ShouldBeTrue();

        var last = (await client.Selections.ListEntries("webshopProducts", new SelectionEntryListQuery { After = first.Entries.Next, Limit = 500 }, ct)).Value;
        last.Entries.HasMore.ShouldBeFalse();
        handler.Requests[1].RequestUri!.Query.ShouldBe("?after=m&limit=500");
    }

    [Fact]
    public async Task GetEntries_keeps_the_order_and_leaves_an_entry_outside_the_selection_without_content()
    {
        using var handler = new StubHandler().Respond(HttpStatusCode.OK, """
            {
              "revision": 1, "trackedRevision": 1, "after": null,
              "items": [{ "id": "gone", "content": null }, { "id": "chair-1", "content": { "properties": [], "related": {} } }]
            }
            """);
        using var client = Client(handler);

        var result = (await client.Selections.GetEntries("webshopProducts", ["gone", "chair-1"], TestContext.Current.CancellationToken)).Value;

        result.Entries.Items.Select(entry => (entry.Id.Value, entry.Content.HasValue)).ShouldBe([("gone", false), ("chair-1", true)]);
        result.Entries.HasMore.ShouldBeFalse();
        var request = handler.Requests.Single();
        request.Method.ShouldBe(HttpMethod.Post);
        request.RequestUri!.AbsolutePath.ShouldBe("/v1/selections/webshopProducts/entries/read");
        request.Body.ShouldBe("""{"ids":["gone","chair-1"]}""");
    }

    [Fact]
    public async Task Limits_are_checked_before_the_request()
    {
        using var handler = new StubHandler();
        using var client = Client(handler);
        var ct = TestContext.Current.CancellationToken;

        (await client.Selections.ListEntries("a", new SelectionEntryListQuery { Limit = 0 }, ct)).Error.ShouldBeOfType<ValidationError>();
        (await client.Selections.ListEntries("a", new SelectionEntryListQuery { Limit = 501 }, ct)).Error.ShouldBeOfType<ValidationError>();
        (await client.Selections.GetEntries("a", [], ct)).Error.ShouldBeOfType<ValidationError>();
        (await client.Selections.GetEntries("a", [.. Enumerable.Range(0, 501).Select(i => CardId.From($"e{i}"))], ct)).Error.ShouldBeOfType<ValidationError>();
        handler.RequestCount.ShouldBe(0);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, typeof(NotFoundError))]
    [InlineData(HttpStatusCode.Forbidden, typeof(ForbiddenError))]
    [InlineData(HttpStatusCode.BadRequest, typeof(ValidationError))]
    public async Task Refusals_are_typed_errors(HttpStatusCode status, Type error)
    {
        using var handler = new StubHandler().Respond(status, """{ "detail": "no" }""");
        using var client = Client(handler);

        (await client.Selections.ListEntries("a", cancellationToken: TestContext.Current.CancellationToken)).Error.ShouldBeOfType(error);
    }

    [Theory]
    [InlineData("""{ "revision": 1 }""")]
    [InlineData("""{ "revision": 1, "items": [null] }""")]
    [InlineData("""{ "revision": 1, "items": [{ "id": "a", "content": { "properties": [null], "related": {} } }] }""")]
    [InlineData("""{ "revision": 1, "items": [{ "id": "a", "content": { "properties": [], "related": { "brand": [null] } } }] }""")]
    public async Task A_malformed_response_is_an_unexpected_error(string body)
    {
        using var handler = new StubHandler().Respond(HttpStatusCode.OK, body);
        using var client = Client(handler);

        (await client.Selections.ListEntries("a", cancellationToken: TestContext.Current.CancellationToken)).Error.ShouldBeOfType<UnexpectedError>();
    }
}
