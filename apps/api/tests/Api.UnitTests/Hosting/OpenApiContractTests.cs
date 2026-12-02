using System.Text.Json.Serialization;
using Api.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;

namespace Api.UnitTests.Hosting;

// The contract's transformers on shapes that the template's own endpoints do not have, but a product's module may (X8).
public sealed class OpenApiContractTests
{
    // An enum with the default string converter: the generator lists its values itself, and null with them where the enum may be null.
    [JsonConverter(typeof(JsonStringEnumConverter<Shade>))]
    public enum Shade
    {
        Light,
        Dark,
    }

    // A nullable enum of the default converter refers to the enum's schema and may be null, as one of a custom converter does, so the
    // enum's members have names (N11z) and the document builds.
    [Fact]
    public async Task BuildOpenApiDocument_NullableEnumOfTheDefaultConverter_RefersToTheEnumAndMayBeNull()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Services.AddApiContract();
        await using var app = builder.Build();
        app.Urls.Add("http://127.0.0.1:0");
        app.MapGet("/v1/shades", () => new ShadeResponse(null, [Shade.Dark, null]));
        await app.StartAsync(TestContext.Current.CancellationToken);

        var document = await app.Services.GetRequiredKeyedService<IOpenApiDocumentProvider>("v1").GetOpenApiDocumentAsync(TestContext.Current.CancellationToken);

        var answer = (OpenApiSchema)document.Components!.Schemas![nameof(ShadeResponse)];
        var field = answer.Properties!["shade"];
        var item = answer.Properties["shades"].Items!;
        (field.OneOf!.Count, item.OneOf!.Count).ShouldBe((2, 2));
        ((OpenApiSchemaReference)field.OneOf[1]).Reference.Id.ShouldBe(nameof(Shade));
        ((OpenApiSchema)document.Components.Schemas[nameof(Shade)]).Extensions!["x-enumNames"].ShouldNotBeNull();
    }

    public sealed record ShadeResponse(Shade? Shade, IReadOnlyList<Shade?> Shades);
}
