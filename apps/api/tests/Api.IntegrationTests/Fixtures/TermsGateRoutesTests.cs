using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;

namespace Api.IntegrationTests.Fixtures;

// The body that TermsGateRoutes sends. Routing answers 415 before the gate when the body's content type is not one that the endpoint
// accepts (IAcceptsMetadata), so the body has a type that the endpoint accepts.
public sealed class TermsGateRoutesTests
{
    [Fact]
    public void BodyFor_AnEndpointThatAcceptsNoStatedType_IsJson()
    {
        var body = TermsGateRoutes.BodyFor(EndpointAccepting());

        body.Headers.ContentType?.MediaType.ShouldBe("application/json");
    }

    [Fact]
    public void BodyFor_AnEndpointThatAcceptsAForm_IsAForm()
    {
        var body = TermsGateRoutes.BodyFor(EndpointAccepting("multipart/form-data"));

        body.Headers.ContentType?.MediaType.ShouldBe("multipart/form-data");
    }

    [Fact]
    public void BodyFor_AnEndpointThatAcceptsAnotherType_HasThatType()
    {
        var body = TermsGateRoutes.BodyFor(EndpointAccepting("text/csv"));

        body.Headers.ContentType?.MediaType.ShouldBe("text/csv");
    }

    private static RouteEndpoint EndpointAccepting(params string[] contentTypes) =>
        new(
            _ => Task.CompletedTask,
            RoutePatternFactory.Parse("/v1/me/files"),
            0,
            contentTypes.Length == 0 ? EndpointMetadataCollection.Empty : new EndpointMetadataCollection(new AcceptsMetadata(contentTypes)),
            "upload");
}
