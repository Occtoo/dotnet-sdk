using System.Net;
using Occtoo.Authentication;
using Occtoo.Events;
using Occtoo.Selections;
using Shouldly;
using Xunit;
using SortDirection = Occtoo.Cards.SortDirection;

namespace Occtoo.Sdk.Tests.Selections;

public class SelectionsClientTests
{
    private const string SelectionBody = """
        {
          "id": "webshopProducts", "name": "Webshop products", "revision": 2,
          "content": {
            "cardDefinitionId": "products", "properties": ["name", "parentSku"],
            "segments": { "include": ["summerEdit"], "exclude": ["clearance"] },
            "related": [{
              "relationId": "productBrand", "direction": "Inbound", "name": "brand", "single": true, "properties": ["name"],
              "order": { "by": "name", "direction": "Desc" }, "segments": { "include": [], "exclude": [] },
              "related": [{
                "relationId": "brandLogo", "direction": "Outbound", "name": "brandLogo", "single": false, "properties": [],
                "order": null, "segments": { "include": ["approved"], "exclude": [] }, "related": []
              }]
            }]
          },
          "etag": 7, "createdAt": "2026-12-24T10:00:00Z", "updatedAt": "2026-12-24T11:00:00Z"
        }
        """;

    private static readonly SelectionContent Products = SelectionContent.Of("products").Select("name");

    private static OcctooClient Client(StubHandler handler) =>
        new(new HttpClient(handler), new OcctooClientOptions { Credential = OcctooCredential.ApiKey(ApiKey.From("key-1")) });

    [Fact]
    public async Task Get_reads_the_content_with_its_related_steps()
    {
        using var handler = new StubHandler().Respond(HttpStatusCode.OK, SelectionBody);
        using var client = Client(handler);

        var selection = (await client.Selections.Get("webshopProducts", TestContext.Current.CancellationToken)).Value;

        selection.Id.Value.ShouldBe("webshopProducts");
        selection.Name.ShouldBe("Webshop products");
        selection.Revision.ShouldBe(2);
        selection.ETag.Value.ShouldBe(7u);
        selection.Content.CardDefinitionId.Value.ShouldBe("products");
        selection.Content.Properties.Select(property => property.Value).ShouldBe(["name", "parentSku"]);
        selection.Content.IncludeSegments.ShouldHaveSingleItem().Value.ShouldBe("summerEdit");
        selection.Content.ExcludeSegments.ShouldHaveSingleItem().Value.ShouldBe("clearance");

        var brand = selection.Content.Related.ShouldHaveSingleItem();
        brand.RelationId.Value.ShouldBe("productBrand");
        brand.Direction.GetValueOrThrow().ShouldBe(SelectionDirection.Inbound);
        brand.Name.ShouldBe("brand");
        brand.IsSingle.ShouldBeTrue();
        brand.Order.GetValueOrThrow().ShouldBe(new SelectionOrder("name", SortDirection.Descending));

        var logo = brand.Related.ShouldHaveSingleItem();
        logo.Direction.GetValueOrThrow().ShouldBe(SelectionDirection.Outbound);
        logo.Order.HasNoValue.ShouldBeTrue();
        logo.IncludeSegments.ShouldHaveSingleItem().Value.ShouldBe("approved");
        handler.Requests.Single().RequestUri!.AbsoluteUri.ShouldBe("https://api.occtoo.com/v1/selections/webshopProducts");
    }

    [Fact]
    public async Task Create_sends_the_whole_content()
    {
        using var handler = new StubHandler().Respond(HttpStatusCode.Created, SelectionBody);
        using var client = Client(handler);

        var content = SelectionContent.Of("products")
            .Select("name", "parentSku")
            .InSegments("summerEdit")
            .NotInSegments("clearance")
            .WithRelated(
                SelectionRelated.Inbound("productBrand")
                    .Named("brand")
                    .OnlyFirst()
                    .Select("name")
                    .OrderedBy("name", SortDirection.Descending)
                    .WithRelated(SelectionRelated.Outbound("brandLogo").InSegments("approved").NotInSegments("old")));

        (await client.Selections.Create(new CreateSelection("webshopProducts", "Webshop products", content),
            TestContext.Current.CancellationToken)).IsSuccess.ShouldBeTrue();

        var request = handler.Requests.Single();
        request.Method.ShouldBe(HttpMethod.Post);
        request.RequestUri!.AbsolutePath.ShouldBe("/v1/selections");
        request.Body.ShouldBe(
            """{"id":"webshopProducts","name":"Webshop products","content":{"cardDefinitionId":"products","properties":["name","parentSku"],"segments":{"include":["summerEdit"],"exclude":["clearance"]},"related":[{"relationId":"productBrand","direction":"Inbound","name":"brand","single":true,"properties":["name"],"order":{"by":"name","direction":"Desc"},"segments":{"include":[],"exclude":[]},"related":[{"relationId":"brandLogo","direction":"Outbound","name":"brandLogo","single":false,"properties":[],"segments":{"include":["approved"],"exclude":["old"]},"related":[]}]}]}}""");
    }

    [Fact]
    public async Task Update_replaces_name_and_content_and_sends_the_etag_only_when_given()
    {
        using var handler = new StubHandler().RespondAlways(HttpStatusCode.OK, SelectionBody);
        using var client = Client(handler);
        var ct = TestContext.Current.CancellationToken;

        var selection = (await client.Selections.Get("webshopProducts", ct)).Value;
        (await client.Selections.Update(selection.Id, new UpdateSelection("New name", Products, selection.ETag), ct)).IsSuccess.ShouldBeTrue();
        (await client.Selections.Update(selection.Id, new UpdateSelection("New name", Products), ct)).IsSuccess.ShouldBeTrue();

        handler.Requests[1].Method.ShouldBe(HttpMethod.Put);
        handler.Requests[1].RequestUri!.AbsolutePath.ShouldBe("/v1/selections/webshopProducts");
        handler.Requests[1].Header("If-Match").ShouldBe("\"7\"");
        handler.Requests[1].Body.ShouldBe(
            """{"name":"New name","content":{"cardDefinitionId":"products","properties":["name"],"segments":{"include":[],"exclude":[]},"related":[]}}""");
        handler.Requests[2].Header("If-Match").ShouldBeNull();
    }

    [Fact]
    public async Task Delete_sends_the_etag_only_when_given()
    {
        using var handler = new StubHandler().RespondAlways(HttpStatusCode.NoContent, "");
        using var client = Client(handler);
        var ct = TestContext.Current.CancellationToken;

        (await client.Selections.Delete("webshopProducts", cancellationToken: ct)).IsSuccess.ShouldBeTrue();
        (await client.Selections.Delete("webshopProducts", ETag.From(7), ct)).IsSuccess.ShouldBeTrue();

        handler.Requests[0].Method.ShouldBe(HttpMethod.Delete);
        handler.Requests[0].Header("If-Match").ShouldBeNull();
        handler.Requests[1].Header("If-Match").ShouldBe("\"7\"");
    }

    [Theory]
    [InlineData(HttpStatusCode.Conflict)]
    [InlineData(HttpStatusCode.PreconditionFailed)]
    public async Task A_taken_id_and_a_stale_etag_are_conflicts(HttpStatusCode status)
    {
        using var handler = new StubHandler().RespondAlways(status, """{ "detail": "no" }""");
        using var client = Client(handler);
        var ct = TestContext.Current.CancellationToken;

        (await client.Selections.Create(new CreateSelection("webshopProducts", "Webshop products", Products), ct)).Error.ShouldBeOfType<ConflictError>();
        (await client.Selections.Update("webshopProducts", new UpdateSelection("Webshop products", Products, ETag.From(1)), ct)).Error.ShouldBeOfType<ConflictError>();
        (await client.Selections.Delete("webshopProducts", ETag.From(1), ct)).Error.ShouldBeOfType<ConflictError>();
    }

    [Fact]
    public async Task List_carries_its_filters()
    {
        using var handler = new StubHandler()
            .Respond(HttpStatusCode.OK, $$"""{ "items": [{{SelectionBody}}], "after": "next-page", "totalCount": 12 }""");
        using var client = Client(handler);

        var page = (await client.Selections.List(new SelectionListQuery
        {
            Name = "web shop",
            UpdatedFrom = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero),
            Page = new PageRequest { After = PageCursor.From("p1"), Limit = 10, IncludeTotal = true },
        }, TestContext.Current.CancellationToken)).Value;

        page.Items.ShouldHaveSingleItem().Id.Value.ShouldBe("webshopProducts");
        page.Next.GetValueOrThrow().Value.ShouldBe("next-page");
        page.Total.GetValueOrThrow().ShouldBe(12);
        handler.Requests.Single().RequestUri!.PathAndQuery.ShouldBe(
            "/v1/selections?name=web%20shop&updatedFrom=2026-12-01T00%3A00%3A00.0000000Z&after=p1&limit=10&includeTotalCount=true");
    }

    // Sent without a direction, Occtoo would save the step as Outbound.
    [Fact]
    public async Task A_direction_this_sdk_does_not_know_is_not_written_back()
    {
        using var handler = new StubHandler().Respond(HttpStatusCode.OK, SelectionBody.Replace("Inbound", "Sideways", StringComparison.Ordinal));
        using var client = Client(handler);
        var ct = TestContext.Current.CancellationToken;

        var selection = (await client.Selections.Get("webshopProducts", ct)).Value;
        selection.Content.Related[0].Direction.HasNoValue.ShouldBeTrue();

        (await client.Selections.Update(selection.Id, new UpdateSelection(selection.Name, selection.Content), ct)).Error.ShouldBeOfType<ValidationError>();
        handler.RequestCount.ShouldBe(1);
    }

    // A dot segment would be resolved away and send the request to another route.
    [Theory]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData(" ")]
    public void A_selection_id_is_not_blank_or_a_dot_segment(string id) =>
        SelectionId.TryFrom(id, out _).ShouldBeFalse();

    [Fact]
    public async Task Missing_arguments_are_validation_errors()
    {
        using var handler = new StubHandler();
        using var client = Client(handler);
        var ct = TestContext.Current.CancellationToken;

        (await client.Selections.Create(null!, ct)).Error.ShouldBeOfType<ValidationError>();
        (await client.Selections.Create(new CreateSelection("a", "A", null!), ct)).Error.ShouldBeOfType<ValidationError>();
        (await client.Selections.Update("a", null!, ct)).Error.ShouldBeOfType<ValidationError>();
        handler.RequestCount.ShouldBe(0);
    }
}
