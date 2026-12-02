namespace Api.ArchitectureTests.Fixtures;

// X9: the product's rows of the architecture tests whose tables name each entry. The template ships this file empty and never changes it,
// as ProductTenantTables (X8).
internal static class ProductArchitectureRows
{
    // The packages that a product module's Infrastructure project references, by module, beside the template's row (ProjectReferenceTests).
    public static readonly Dictionary<string, string[]> InfrastructurePackages = new(StringComparer.Ordinal);

    // The product's messages whose handlers call an external service (ExternalCallTransactionTests).
    public static readonly Type[] ExternalServiceCallers = [];

    // The product's operations whose 201 names the new resource in Location, because a GET reads it (OpenApiContractTests).
    public static readonly string[] CreatedWithLocation = [];
}
