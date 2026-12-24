using System.Net;
using System.Text.Json;
using CSharpFunctionalExtensions;
using Occtoo.Assets;
using Occtoo.Authentication;
using Occtoo.Sources;
using Shouldly;
using Xunit;

namespace Occtoo.Sdk.Tests.Sources;

public class SourceManagementTests
{
    private const string SourceBody = """
        {
          "id": "products",
          "name": "Products",
          "description": null,
          "status": "Active",
          "type": "Media",
          "createdAt": "2026-09-01T10:00:00Z",
          "updatedAt": "2026-09-02T11:30:00Z"
        }
        """;

    private const string PropertyBody = """
        { "id": "tags", "displayName": "Tags", "description": "Marketing tags", "type": "List", "delimiter": ",", "state": "Active" }
        """;

    private const string RootFolderBody = """
        { "id": "2f1d4a3c-0000-4000-8000-000000000001", "parentId": null, "displayName": "Products", "safeName": "products", "path": "products", "isSystem": true, "createdAt": "2026-09-01T10:00:00Z", "updatedAt": "2026-09-01T10:00:00Z" }
        """;

    private static readonly SourceId Products = SourceId.From("products");

    private static readonly FolderId RootFolder = FolderId.From(Guid.Parse("2f1d4a3c-0000-4000-8000-000000000001"));

    private static OcctooClient Client(StubHandler handler) =>
        new(new HttpClient(handler), new OcctooClientOptions
        {
            Credential = OcctooCredential.ApiKey(ApiKey.From("key-1")),
        });

    [Fact]
    public async Task List_carries_filters_in_the_query_and_maps_the_page()
    {
        using var handler = new StubHandler().Respond(HttpStatusCode.OK, $$"""
            { "items": [{{SourceBody}}], "after": null, "totalCount": null }
            """);
        using var client = Client(handler);

        var result = await client.Sources.List(new SourceListQuery
        {
            Name = "prod",
            Type = SourceType.Generic,
            Status = SourceStatus.Active,
            UpdatedFrom = DateTimeOffset.Parse("2026-09-01T00:00:00Z", null),
        }, TestContext.Current.CancellationToken);

        var page = result.Value;
        var source = page.Items.ShouldHaveSingleItem();
        source.Id.ShouldBe(Products);
        source.Description.HasNoValue.ShouldBeTrue();
        source.Status.ShouldBe(SourceStatus.Active);
        source.Type.ShouldBe(SourceType.Media);
        page.Next.HasNoValue.ShouldBeTrue();
        page.HasMore.ShouldBeFalse();

        handler.Requests.Single().RequestUri!.AbsoluteUri.ShouldBe(
            "https://api.occtoo.com/v1/sources?name=prod&type=Generic&status=Active"
            + "&updatedFrom=2026-09-01T00%3A00%3A00.0000000Z&limit=50");
    }

    [Fact]
    public async Task Get_reads_one_source()
    {
        using var handler = new StubHandler().Respond(HttpStatusCode.OK, SourceBody);
        using var client = Client(handler);

        var result = await client.Sources.Get(Products, TestContext.Current.CancellationToken);

        result.Value.Name.ShouldBe("Products");
        handler.Requests.Single().RequestUri!.AbsoluteUri.ShouldBe("https://api.occtoo.com/v1/sources/products");
    }

    [Fact]
    public async Task Create_posts_the_source()
    {
        using var handler = new StubHandler().Respond(HttpStatusCode.Created, SourceBody);
        using var client = Client(handler);

        var result = await client.Sources.Create(
            new CreateSource(Products, "Products") { Description = "Catalog" },
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        var request = handler.Requests.Single();
        request.Method.ShouldBe(HttpMethod.Post);
        request.RequestUri!.AbsoluteUri.ShouldBe("https://api.occtoo.com/v1/sources");
        request.Body.ShouldBe("""{"id":"products","name":"Products","description":"Catalog","type":"Generic"}""");
    }

    [Fact]
    public async Task Create_sends_the_type_when_given()
    {
        using var handler = new StubHandler().Respond(HttpStatusCode.Created, SourceBody);
        using var client = Client(handler);

        var result = await client.Sources.Create(
            new CreateSource(Products, "Products") { Type = SourceType.Media },
            TestContext.Current.CancellationToken);

        result.Value.Type.ShouldBe(SourceType.Media);
        handler.Requests.Single().Body.ShouldBe("""{"id":"products","name":"Products","type":"Media"}""");
    }

    [Fact]
    public async Task Update_patches_only_the_given_fields()
    {
        using var handler = new StubHandler().Respond(HttpStatusCode.OK, SourceBody);
        using var client = Client(handler);

        await client.Sources.Update(
            Products,
            new UpdateSource { Description = "" },
            TestContext.Current.CancellationToken);

        var request = handler.Requests.Single();
        request.Method.ShouldBe(HttpMethod.Patch);
        request.Body.ShouldBe("""{"description":""}""");
    }

    [Fact]
    public async Task Delete_succeeds_when_the_cleanup_is_accepted()
    {
        using var handler = new StubHandler().Respond(_ => new HttpResponseMessage(HttpStatusCode.Accepted));
        using var client = Client(handler);

        var result = await client.Sources.Delete(Products, TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        handler.Requests.Single().Method.ShouldBe(HttpMethod.Delete);
    }

    [Fact]
    public async Task ListProperties_maps_typed_and_untyped_properties()
    {
        using var handler = new StubHandler().Respond(HttpStatusCode.OK, $$"""
            {
              "items": [
                {{PropertyBody}},
                { "id": "legacy", "displayName": "Legacy", "description": null, "type": null, "delimiter": null, "state": "Deleting" },
                { "id": "wild", "displayName": "Wild", "description": null, "type": "Wildcard", "delimiter": null, "state": "Active" }
              ],
              "after": "next",
              "totalCount": null
            }
            """);
        using var client = Client(handler);

        var result = await client.Sources.ListProperties(
            Products, new PageRequest { Limit = 10 }, TestContext.Current.CancellationToken);

        var page = result.Value;
        page.Items.Count.ShouldBe(3);
        page.Items[0].Type.GetValueOrThrow().ShouldBe(SourcePropertyType.List);
        page.Items[0].Delimiter.GetValueOrThrow().Value.ShouldBe(",");
        page.Items[1].Type.HasNoValue.ShouldBeTrue();
        page.Items[1].State.ShouldBe(SourcePropertyState.Deleting);
        page.Items[2].Type.HasNoValue.ShouldBeTrue(); // a type name this SDK does not know reads as untyped
        page.Next.GetValueOrThrow().Value.ShouldBe("next");
        page.HasMore.ShouldBeTrue();

        handler.Requests.Single().RequestUri!.AbsoluteUri
            .ShouldBe("https://api.occtoo.com/v1/sources/products/properties?limit=10");
    }

    [Fact]
    public async Task UpsertProperty_puts_the_metadata_with_the_type_as_its_name()
    {
        using var handler = new StubHandler().Respond(HttpStatusCode.OK, PropertyBody);
        using var client = Client(handler);

        var result = await client.Sources.UpsertProperty(
            Products,
            PropertyId.From("tags"),
            new UpsertSourceProperty("Tags") { Type = SourcePropertyType.List, Delimiter = Delimiter.From(",") },
            TestContext.Current.CancellationToken);

        result.Value.Id.Value.ShouldBe("tags");
        var request = handler.Requests.Single();
        request.Method.ShouldBe(HttpMethod.Put);
        request.RequestUri!.AbsoluteUri.ShouldBe("https://api.occtoo.com/v1/sources/products/properties/tags");
        request.Body.ShouldBe("""{"displayName":"Tags","type":"List","delimiter":","}""");
    }

    [Fact]
    public async Task UpsertProperties_patches_the_collection_once_and_returns_each_property()
    {
        using var handler = new StubHandler().Respond(HttpStatusCode.OK, $$"""
            { "items": [{{PropertyBody}}, { "id": "color", "displayName": "Color", "type": "Text", "state": "Active" }] }
            """);
        using var client = Client(handler);
        var result = await client.Sources.UpsertProperties(Products, new Dictionary<PropertyId, UpsertSourceProperty>
        {
            ["tags"] = new("Tags") { Type = SourcePropertyType.List, Delimiter = Delimiter.From(",") },
            ["color"] = new("Color") { Description = "" },
        }, TestContext.Current.CancellationToken);

        result.Value.Select(property => property.Id.Value).ShouldBe(["tags", "color"]);
        result.Value[1].State.GetValueOrThrow().ShouldBe(SourcePropertyState.Active);
        var request = handler.Requests.Single();
        request.Method.ShouldBe(HttpMethod.Patch);
        request.RequestUri!.AbsoluteUri.ShouldBe("https://api.occtoo.com/v1/sources/products/properties");
        request.Body.ShouldBe("""{"properties":[{"displayName":"Tags","type":"List","delimiter":",","id":"tags"},{"displayName":"Color","description":"","id":"color"}]}""");
    }

    [Fact]
    public async Task UpsertProperties_rejects_an_invalid_batch_before_sending()
    {
        using var handler = new StubHandler();
        using var client = Client(handler);
        var properties = new Dictionary<PropertyId, UpsertSourceProperty>();
        var empty = await client.Sources.UpsertProperties(Products, properties, TestContext.Current.CancellationToken);
        empty.Error.ShouldBeOfType<ValidationError>();

        properties["color"] = new("Color");
        properties["tags"] = new("Tags") { Type = SourcePropertyType.List };
        var invalid = await client.Sources.UpsertProperties(Products, properties, TestContext.Current.CancellationToken);
        invalid.Error.ShouldBeOfType<ValidationError>();
        handler.RequestCount.ShouldBe(0);
    }

    [Fact]
    public async Task DeleteProperty_and_GetProperty_target_the_property_route()
    {
        using var handler = new StubHandler()
            .Respond(HttpStatusCode.OK, PropertyBody)
            .Respond(_ => new HttpResponseMessage(HttpStatusCode.Accepted));
        using var client = Client(handler);

        var property = await client.Sources.GetProperty(Products, PropertyId.From("tags"), TestContext.Current.CancellationToken);
        property.Value.DisplayName.ShouldBe("Tags");

        var deleted = await client.Sources.DeleteProperty(Products, PropertyId.From("tags"), TestContext.Current.CancellationToken);
        deleted.IsSuccess.ShouldBeTrue();
        handler.Requests[1].Method.ShouldBe(HttpMethod.Delete);
    }

    [Fact]
    public async Task ListFolders_carries_the_parent_in_the_query_and_maps_its_children()
    {
        using var handler = new StubHandler().Respond(HttpStatusCode.OK, """
            {
              "items": [
                { "id": "2f1d4a3c-0000-4000-8000-000000000002", "parentId": "2f1d4a3c-0000-4000-8000-000000000001", "displayName": "Shoes", "safeName": "shoes", "path": "products/shoes", "isSystem": false, "createdAt": "2026-09-01T10:00:00Z", "updatedAt": "2026-09-02T11:30:00Z" }
              ],
              "after": "next",
              "totalCount": null
            }
            """);
        using var client = Client(handler);

        var result = await client.Sources.ListFolders(
            Products, RootFolder, new PageRequest { Limit = 10 }, TestContext.Current.CancellationToken);

        var page = result.Value;
        var folder = page.Items.ShouldHaveSingleItem();
        folder.ParentId.GetValueOrThrow().ShouldBe(RootFolder);
        folder.Path.ShouldBe("products/shoes");
        folder.IsSystem.ShouldBeFalse();
        page.Next.GetValueOrThrow().Value.ShouldBe("next");

        handler.Requests.Single().RequestUri!.AbsoluteUri
            .ShouldBe("https://api.occtoo.com/v1/sources/products/folders?parentId=2f1d4a3c-0000-4000-8000-000000000001&limit=10");
    }

    [Fact]
    public async Task GetFolder_reads_the_root_folder()
    {
        using var handler = new StubHandler().Respond(HttpStatusCode.OK, RootFolderBody);
        using var client = Client(handler);

        var result = await client.Sources.GetFolder(Products, RootFolder, TestContext.Current.CancellationToken);

        result.Value.IsSystem.ShouldBeTrue();
        result.Value.ParentId.HasNoValue.ShouldBeTrue();
        handler.Requests.Single().RequestUri!.AbsoluteUri
            .ShouldBe("https://api.occtoo.com/v1/sources/products/folders/2f1d4a3c-0000-4000-8000-000000000001");
    }

    [Fact]
    public async Task Folder_writes_send_their_bodies_to_the_folder_routes()
    {
        var shoes = FolderId.From(Guid.Parse("2f1d4a3c-0000-4000-8000-000000000002"));
        using var handler = new StubHandler()
            .Respond(HttpStatusCode.Created, RootFolderBody)
            .Respond(HttpStatusCode.OK, RootFolderBody)
            .Respond(HttpStatusCode.OK, RootFolderBody)
            .Respond(HttpStatusCode.NoContent, "");
        using var client = Client(handler);
        var ct = TestContext.Current.CancellationToken;

        (await client.Sources.CreateFolder(Products, new CreateSourceFolder(RootFolder, "Shoes", FolderSafeName.From("shoes")), ct)).IsSuccess.ShouldBeTrue();
        (await client.Sources.RenameFolder(Products, shoes, "Footwear", ct)).IsSuccess.ShouldBeTrue();
        (await client.Sources.MoveFolder(Products, shoes, RootFolder, ct)).IsSuccess.ShouldBeTrue();
        (await client.Sources.DeleteFolder(Products, shoes, ct)).IsSuccess.ShouldBeTrue();

        var folders = "https://api.occtoo.com/v1/sources/products/folders";
        var requests = handler.Requests;
        (requests[0].Method, requests[0].RequestUri!.AbsoluteUri).ShouldBe((HttpMethod.Post, folders));
        JsonDocument.Parse(requests[0].Body!).RootElement.GetProperty("safeName").GetString().ShouldBe("shoes");
        (requests[1].Method, requests[1].RequestUri!.AbsoluteUri).ShouldBe((HttpMethod.Patch, $"{folders}/{shoes.Value:D}"));
        requests[1].Body.ShouldBe("""{"displayName":"Footwear"}""");
        (requests[2].Method, requests[2].RequestUri!.AbsoluteUri).ShouldBe((HttpMethod.Post, $"{folders}/{shoes.Value:D}/move"));
        requests[2].Body.ShouldBe($$"""{"parentId":"{{RootFolder.Value:D}}"}""");
        (requests[3].Method, requests[3].RequestUri!.AbsoluteUri).ShouldBe((HttpMethod.Delete, $"{folders}/{shoes.Value:D}"));
    }

    [Fact]
    public void A_folder_safe_name_is_letters_and_digits_only()
    {
        FolderSafeName.TryFrom("shoes2026").IsSuccess.ShouldBeTrue();
        FolderSafeName.TryFrom("new shoes").IsSuccess.ShouldBeFalse();
        FolderSafeName.TryFrom("a/b").IsSuccess.ShouldBeFalse();
        FolderSafeName.TryFrom("").IsSuccess.ShouldBeFalse();
    }

    [Fact]
    public async Task Purge_posts_to_the_purge_route_and_returns_the_source()
    {
        using var handler = new StubHandler().Respond(HttpStatusCode.Accepted, SourceBody.Replace("\"Active\"", "\"Purging\""));
        using var client = Client(handler);

        var result = await client.Sources.Purge(Products, TestContext.Current.CancellationToken);

        result.Value.Status.GetValueOrThrow().ShouldBe(SourceStatus.Purging);
        handler.Requests.Single().Method.ShouldBe(HttpMethod.Post);
        handler.Requests.Single().RequestUri!.AbsoluteUri.ShouldBe("https://api.occtoo.com/v1/sources/products/purge");
    }

    [Fact]
    public async Task DeleteProperties_repeats_the_id_parameter_and_refuses_an_empty_list()
    {
        using var handler = new StubHandler().Respond(HttpStatusCode.NoContent, "");
        using var client = Client(handler);
        var ct = TestContext.Current.CancellationToken;

        (await client.Sources.DeleteProperties(Products, [], ct)).Error.ShouldBeOfType<ValidationError>();
        (await client.Sources.DeleteProperties(Products, [PropertyId.From("color"), PropertyId.From("size")], ct)).IsSuccess.ShouldBeTrue();

        var request = handler.Requests.ShouldHaveSingleItem();
        request.Method.ShouldBe(HttpMethod.Delete);
        request.RequestUri!.AbsoluteUri.ShouldBe("https://api.occtoo.com/v1/sources/products/properties?id=color&id=size");
    }

    [Fact]
    public async Task A_rejection_classifies_like_every_other_surface()
    {
        using var handler = new StubHandler().Respond(HttpStatusCode.NotFound, """{ "title": "no such source" }""");
        using var client = Client(handler);

        var result = await client.Sources.Get(Products, TestContext.Current.CancellationToken);

        result.Error.ShouldBeOfType<NotFoundError>().Message.ShouldContain("no such source");
    }

    [Fact]
    public async Task Totals_are_requested_only_when_asked_for()
    {
        using var handler = new StubHandler()
            .Respond(HttpStatusCode.OK, """{ "items": [], "after": null, "totalCount": 42 }""");
        using var client = Client(handler);

        var result = await client.Sources.ListProperties(
            Products, new PageRequest { IncludeTotal = true }, TestContext.Current.CancellationToken);

        result.Value.Total.GetValueOrThrow().ShouldBe(42);
        handler.Requests.Single().RequestUri!.Query.ShouldBe("?limit=50&includeTotalCount=true");
    }

    [Fact]
    public async Task A_list_type_without_a_delimiter_and_a_scalar_with_one_fail_before_the_request()
    {
        using var handler = new StubHandler();
        using var client = Client(handler);

        var missing = await client.Sources.UpsertProperty(Products, PropertyId.From("tags"),
            new UpsertSourceProperty("Tags") { Type = SourcePropertyType.LocalizedList }, TestContext.Current.CancellationToken);
        missing.Error.ShouldBeOfType<ValidationError>();

        var stray = await client.Sources.UpsertProperty(Products, PropertyId.From("price"),
            new UpsertSourceProperty("Price") { Type = SourcePropertyType.Decimal, Delimiter = Delimiter.From(",") },
            TestContext.Current.CancellationToken);
        stray.Error.ShouldBeOfType<ValidationError>();

        handler.RequestCount.ShouldBe(0);
    }

    [Fact]
    public async Task An_incomplete_source_is_an_unexpected_error_not_an_exception()
    {
        using var handler = new StubHandler().Respond(HttpStatusCode.OK, "{}");
        using var client = Client(handler);

        var result = await client.Sources.Get(Products, TestContext.Current.CancellationToken);

        result.Error.ShouldBeOfType<UnexpectedError>();
    }

    [Fact]
    public async Task Enum_values_this_sdk_does_not_know_read_as_absent_instead_of_failing_the_page()
    {
        using var handler = new StubHandler()
            .Respond(HttpStatusCode.OK, """{ "items": [{ "id": "p", "name": "P", "status": "Archived", "type": "Stream", "createdAt": "2026-09-01T00:00:00Z", "updatedAt": "2026-09-01T00:00:00Z" }], "after": null }""")
            .Respond(HttpStatusCode.OK, """{ "id": "tags", "displayName": "Tags", "type": "Vector", "state": "Migrating" }""");
        using var client = Client(handler);

        var source = (await client.Sources.List(cancellationToken: TestContext.Current.CancellationToken)).Value.Items.ShouldHaveSingleItem();
        source.Status.HasNoValue.ShouldBeTrue();
        source.Type.HasNoValue.ShouldBeTrue();

        var property = (await client.Sources.GetProperty(Products, PropertyId.From("tags"), TestContext.Current.CancellationToken)).Value;
        property.Type.HasNoValue.ShouldBeTrue();
        property.State.HasNoValue.ShouldBeTrue();
    }

    [Fact]
    public async Task Blank_names_fail_before_the_request()
    {
        using var handler = new StubHandler();
        using var client = Client(handler);

        (await client.Sources.Create(new CreateSource(Products, " "), TestContext.Current.CancellationToken))
            .Error.ShouldBeOfType<ValidationError>();
        (await client.Sources.UpsertProperty(Products, PropertyId.From("tags"), new UpsertSourceProperty(""), TestContext.Current.CancellationToken))
            .Error.ShouldBeOfType<ValidationError>();

        handler.RequestCount.ShouldBe(0);
    }

    [Theory]
    [InlineData(".")]
    [InlineData("..")]
    public async Task Property_requests_refuse_a_dot_segment_before_the_request(string id)
    {
        using var handler = new StubHandler();
        using var client = Client(handler);
        var ct = TestContext.Current.CancellationToken;

        (await client.Sources.GetProperty(Products, id, ct)).Error.ShouldBeOfType<ValidationError>();
        (await client.Sources.UpsertProperty(Products, id, new UpsertSourceProperty("Dots"), ct)).Error.ShouldBeOfType<ValidationError>();
        (await client.Sources.DeleteProperty(Products, id, ct)).Error.ShouldBeOfType<ValidationError>();
        handler.RequestCount.ShouldBe(0);
    }
}
