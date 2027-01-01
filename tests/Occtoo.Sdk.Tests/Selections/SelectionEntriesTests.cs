using System.Net;
using CSharpFunctionalExtensions;
using Occtoo.Authentication;
using Occtoo.Cards;
using Occtoo.Events;
using Occtoo.Selections;
using Occtoo.Sources;
using Shouldly;
using Xunit;
using SortDirection = Occtoo.Cards.SortDirection;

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
                { "id": "title", "value": { "en": "Chair", "sv": "Stol" }, "lastUpdated": "2026-12-24T10:00:00+00:00" },
                { "id": "price", "value": 12.5, "lastUpdated": null },
                { "id": "onSale", "value": true, "lastUpdated": null },
                { "id": "colors", "value": ["red", "blue"], "lastUpdated": null },
                { "id": "releasedAt", "value": "2026-12-24T10:00:00Z", "lastUpdated": null },
                { "id": "parentSku", "value": null, "lastUpdated": null }
              ],
              "related": {
                "Price list": [{ "id": "low", "content": { "properties": [{ "id": "amount", "value": 10, "lastUpdated": null }], "related": {} } }],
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
        var content = entry.Content;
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
        price.Content.Values.ShouldHaveSingleItem().Value.ShouldBe(PropertyValue.Decimal(10));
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
    public async Task ListEntries_reads_the_text_of_managed_tags_by_language()
    {
        using var handler = new StubHandler().Respond(HttpStatusCode.OK, """
            {
              "revision": 1, "trackedRevision": 1, "after": null,
              "items": [{
                "id": "chair-1",
                "content": {
                  "properties": [
                    { "id": "brand", "value": "gubi", "labels": { "": "GUBI A/S" }, "lastUpdated": null },
                    { "id": "colors", "value": ["black", "red"], "labels": { "en": ["Black", null], "sv": ["Svart", "Röd"] }, "lastUpdated": null },
                    { "id": "season", "value": { "en": "ss", "sv": "ss" }, "labels": { "en": "Summer" }, "lastUpdated": null },
                    { "id": "maker", "value": "ghost", "labels": {}, "lastUpdated": null }
                  ],
                  "related": {}
                }
              }]
            }
            """);
        using var client = Client(handler);

        var result = (await client.Selections.ListEntries("webshopProducts", cancellationToken: TestContext.Current.CancellationToken)).Value;

        result.Entries.Items.Single().Content.Values
            .Select(value => (value.Id.Value, Labels: string.Join("; ", value.Labels.Select(label =>
                $"{label.Language.Map(language => language.Value).GetValueOrDefault("any")}={string.Join(",", label.Texts.Select(text => text.GetValueOrDefault("-")))}"))))
            .ShouldBe(
            [
                ("brand", "any=GUBI A/S"),
                ("colors", "en=Black,-; sv=Svart,Röd"),
                ("season", "en=Summer"),
                ("season", ""),
                ("maker", ""),
            ]);
    }

    [Fact]
    public async Task SearchEntries_sends_the_search_and_reads_the_total()
    {
        using var handler = new StubHandler().Respond(HttpStatusCode.OK,
            """{ "revision": 1, "trackedRevision": 1, "after": "m", "totalCount": 7, "items": [{ "id": "chair-1", "content": { "properties": [], "related": {} } }] }""");
        using var client = Client(handler);

        var result = (await client.Selections.SearchEntries(
            "webshopProducts",
            SelectionEntrySearch.Matching(Where.Text("id").In("chair-1", "gone"), LanguageCode.From("en"))
                .OrderBy("title", SortDirection.Descending)
                .OrderBy("sizes", mode: ListSortMode.Max)
                .WithTotal()
                .Take(500)
                .ContinueAfter(PageCursor.From("c")),
            TestContext.Current.CancellationToken)).Value;

        result.Entries.Total.GetValueOrThrow().ShouldBe(7);
        result.Entries.Next.GetValueOrThrow().Value.ShouldBe("m");
        result.Entries.Items.ShouldHaveSingleItem().Id.Value.ShouldBe("chair-1");
        var request = handler.Requests.Single();
        request.Method.ShouldBe(HttpMethod.Post);
        request.RequestUri!.AbsolutePath.ShouldBe("/v1/selections/webshopProducts/entries/search");
        request.Body.ShouldBe(
            """{"where":{"text":{"property":"id","in":["chair-1","gone"]}},"language":"en","sort":[{"property":"title","direction":"Descending"},{"property":"sizes","direction":"Ascending","mode":"Max"}],"limit":500,"after":"c","includeTotalCount":true}""");
    }

    [Fact]
    public async Task Limits_are_checked_before_the_request()
    {
        using var handler = new StubHandler();
        using var client = Client(handler);
        var ct = TestContext.Current.CancellationToken;

        (await client.Selections.ListEntries("a", new SelectionEntryListQuery { Limit = 0 }, ct)).Error.ShouldBeOfType<ValidationError>();
        (await client.Selections.ListEntries("a", new SelectionEntryListQuery { Limit = 501 }, ct)).Error.ShouldBeOfType<ValidationError>();
        (await client.Selections.SearchEntries("a", null!, ct)).Error.ShouldBeOfType<ValidationError>();
        Should.Throw<ArgumentOutOfRangeException>(() => SelectionEntrySearch.All().Take(501));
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
    [InlineData("""{ "revision": 1, "items": [{ "id": "a", "content": null }] }""")]
    [InlineData("""{ "revision": 1, "items": [{ "id": "a", "content": { "properties": [{ "id": "brand", "value": "gubi", "labels": { "en": 1 } }], "related": {} } }] }""")]
    [InlineData("""{ "revision": 1, "items": [{ "id": "a", "content": { "properties": [null], "related": {} } }] }""")]
    [InlineData("""{ "revision": 1, "items": [{ "id": "a", "content": { "properties": [], "related": { "brand": [null] } } }] }""")]
    public async Task A_malformed_response_is_an_unexpected_error(string body)
    {
        using var handler = new StubHandler().Respond(HttpStatusCode.OK, body);
        using var client = Client(handler);

        (await client.Selections.ListEntries("a", cancellationToken: TestContext.Current.CancellationToken)).Error.ShouldBeOfType<UnexpectedError>();
    }
}
