namespace Api.IntegrationTests.Fixtures;

// X11: the product's rows of the integration tests that name each entry of a list that a product extends, as ProductTenantTables holds
// the product's tenant tables (X8). Each test adds these rows to the template's own. The template ships the file empty and never
// changes it.
internal static class ProductIntegrationRows
{
    // Each list of the product's page contract without a cursor, by its operation id, with its caller: "platform", "user" or "member"
    // (ListParameterBindingTests).
    public static readonly (string OperationId, string Caller)[] Lists = [("ListProjects", "member")];

    // The values that a member's tenant needs to read the product's lists, such as a feature that gates them, set as overrides of its
    // plan (ListParameterBindingTests): true or false for a feature, a number or TestData.Unlimited for a limit.
    public static readonly Dictionary<string, object> ListEntitlements = new(StringComparer.Ordinal) { ["projects.access"] = true };

    // The schema of each product module, in the order in which AddProductModules registers the modules (MigrationStepTests).
    public static readonly string[] Schemas = ["projects"];

    // Each product table under row level security, as "schema.table: forced" (MigratedSchemaTests).
    public static readonly string[] ForcedTables = ["projects.projects: forced"];

    // Each policy of a product table, in the form of MigratedSchemaTests, whose rule has its white space collapsed to one space.
    public static readonly string[] Policies =
    [
        "projects.projects tenant_isolation: PERMISSIVE ALL {public} USING (tenant_id = (NULLIF(current_setting('app.tenant_id'::text, true), ''::text))::uuid) WITH CHECK (tenant_id = (NULLIF(current_setting('app.tenant_id'::text, true), ''::text))::uuid)",
    ];

    // Each privilege of the application role on a product schema, table, sequence or function, in the form of MigratedSchemaTests.
    public static readonly string[] Privileges =
    [
        "schema projects: USAGE",
        "table projects.__ef_migrations_history: SELECT",
        "table projects.projects: DELETE, INSERT, SELECT",
    ];

    // The product's permissions that each built-in role holds (X2): the Owner holds ProductPermissions.Tenant, the Admin
    // ProductPermissions.Admin and ProductPermissions.Member, and the Member ProductPermissions.Member. The Billing manager holds none.
    public static readonly string[] OwnerPermissions = ["tenant.projects.create", "tenant.projects.delete", "tenant.projects.read"];

    public static readonly string[] AdminPermissions = ["tenant.projects.create", "tenant.projects.delete", "tenant.projects.read"];

    public static readonly string[] MemberPermissions = ["tenant.projects.create", "tenant.projects.read"];
}
