using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Api.ErrorHandling;
using Api.Idempotency;
using Api.RateLimiting;
using ControlPlane.Contracts;
using ControlPlane.Contracts.Plans;
using FluentValidation;
using FluentValidation.Validators;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Net.Http.Headers;
using Microsoft.OpenApi;
using SharedKernel;

namespace Api.Hosting;

// N11: the OpenAPI document is the contract every client is generated from. These transformers add what a generated client needs and
// the endpoints do not state: an operation id for each endpoint, the parameters a route group puts in a path, the values of a list's
// sort and filters, the limits of a request and of a list, the values of an enum with a converter of its own, the idempotency key and
// the headers of an answer, the bearer scheme, the members of the one error schema with the enums of the error codes, the enum of the
// permissions, the enums of the entitlement keys, the enum of the audit operations, and a name for each member of every enum. They change the document only. The one rule here that the wire follows is how
// JSON reads a number, because the document describes the numbers from it.
internal static partial class OpenApiContract
{
    private const string BearerScheme = "bearer";

    private const string PermissionSchema = "Permission";

    private const string PermissionsMember = "permissions";

    private const string FeatureKeySchema = "FeatureKey";

    private const string LimitKeySchema = "LimitKey";

    private const string AuditOperationSchema = "AuditOperation";

    private const string AuditOperationsClass = "AuditOperations";

    private const string ProductAuditOperationsClass = "ProductAuditOperations";

    private const string OperationMember = "operation";

    private const string NotificationTypeSchema = "NotificationType";

    private const string NotificationResponseSchema = "NotificationResponse";

    private const string NotificationCatalogClass = "NotificationCatalog";

    private const string ReservedSlugSchema = "ReservedSlug";

    private const string ReservedSlugsClass = "ReservedSlugs";

    private const string TypeMember = "type";

    private const string EnumNamesExtension = "x-enumNames";

    // An idempotent operation replays a saved result: its success or a business rejection. A request that failed validation (400) or
    // authentication (401) saves none (I5, I6).
    private static readonly string[] NeverReplayed = ["400", "401"];

    // How the document declares each header of ResponseHeaders. A header without a declaration here throws, so the build fails.
    private static readonly Dictionary<string, Action<OpenApiOperation>> HeaderDescriptions = new(StringComparer.Ordinal)
    {
        [IdempotencyExecutor.ReplayedHeader] = DescribeReplayed,
        [HeaderNames.Location] = DescribeLocation,
        [HeaderNames.RetryAfter] = DescribeRetryAfter,
    };

    // The host's assembly and each assembly it references, directly or not, that references SharedKernel: only such an assembly can
    // declare an error code, the audit operations or a command's validator, and each module's Domain and Application project is one.
    // The search starts at the host and follows only those references.
    private static IReadOnlyList<Assembly> AssembliesThatReachSharedKernel { get; } = FindAssembliesThatReachSharedKernel();

    // The validator of each command, by the name of the request that carries the command: the validator of XCommand describes XRequest
    // (N8). A command's validator sits in its module's Application project, which reaches SharedKernel, as each module's Domain project
    // does.
    private static Dictionary<string, Type> RequestValidators { get; } = ValidatorsOf("Command")
        .ToDictionary(type => RequestOf(type.BaseType!.GetGenericArguments()[0]), StringComparer.Ordinal);

    // The validator of each query, by the operation that sends the query: the validator of XQuery describes the query parameters of the
    // operation X (N7e, N8), such as the email filter of ListUsers (step r13).
    private static Dictionary<string, Type> QueryValidators { get; } = ValidatorsOf("Query")
        .ToDictionary(type => type.BaseType!.GetGenericArguments()[0].Name[..^"Query".Length], StringComparer.Ordinal);

    // K5: each owner declares its codes in a static class whose name ends with ErrorCodes: SharedKernel, the host, and each module in its
    // Domain project. The document joins them into one enum. ErrorCodeTests checks that it finds every declared code.
    private static IReadOnlyList<string> DeclaredErrorCodes { get; } =
    [
        .. AssembliesThatReachSharedKernel.SelectMany(assembly => assembly.GetTypes())
            .Where(type => type is { IsAbstract: true, IsSealed: true } && type.Name.EndsWith("ErrorCodes", StringComparison.Ordinal))
            .SelectMany(type => type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
            .Where(field => field.FieldType == typeof(ErrorCode))
            .Select(field => ((ErrorCode)field.GetValue(null)!).Value)
            .Distinct()
            .Order(StringComparer.Ordinal),
    ];

    // K3: Audit declares the operation of every audit entry once, in Audit.Domain's AuditOperations, and a product's in
    // ProductAuditOperations (X6). The host does not reference a Domain project (section 2), so it finds the classes by their names, as
    // it finds the error codes. OpenApiContractTests checks the enum.
    private static IReadOnlyList<string> DeclaredAuditOperations { get; } =
    [
        .. AssembliesThatReachSharedKernel.SelectMany(assembly => assembly.GetTypes())
            .Where(type => type is { IsAbstract: true, IsSealed: true, Name: AuditOperationsClass or ProductAuditOperationsClass })
            .SelectMany(type => type.GetFields(BindingFlags.Public | BindingFlags.Static))
            .Where(field => field.IsLiteral)
            .Select(field => (string)field.GetRawConstantValue()!)
            .Order(StringComparer.Ordinal),
    ];

    // U1: Notifications declares every notification type once, in Notifications.Domain's NotificationCatalog, which the host finds by its
    // name, as it finds the audit operations. Its Kinds hold the types.
    private static IReadOnlyList<string> DeclaredNotificationTypes { get; } =
        [.. NotificationCatalogValues("Kinds").Cast<object>().Select(kind => (string)kind.GetType().GetProperty("Key")!.GetValue(kind)!).Order(StringComparer.Ordinal)];

    // ControlPlane declares the slugs no tenant may take once, in ControlPlane.Domain's ReservedSlugs, which the host finds by its name, as
    // it finds the notification catalog. OpenApiContractTests checks the enum.
    private static IReadOnlyList<string> DeclaredReservedSlugs { get; } =
    [
        .. AssembliesThatReachSharedKernel.SelectMany(assembly => assembly.GetTypes())
            .Where(type => type is { IsAbstract: true, IsSealed: true, Name: ReservedSlugsClass })
            .Select(type => (IEnumerable<string>)type.GetField("All", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!)
            .Single(),
    ];

    private static IReadOnlyList<string> ListedPermissions { get; } =
    [
        .. typeof(Permissions).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral)
            .Select(field => (string)field.GetRawConstantValue()!)
            .Order(StringComparer.Ordinal),
    ];

    public static IServiceCollection AddApiContract(this IServiceCollection services) =>
        services
            // A number is a JSON number, never a string: the web defaults read one from a string, and the document would then call each
            // number an integer or a string.
            .ConfigureHttpJsonOptions(options => options.SerializerOptions.NumberHandling = JsonNumberHandling.Strict)
            .AddOpenApi(options =>
            {
                options.CreateSchemaReferenceId = NameSchema;
                options
                    .AddOperationTransformer(NameOperation)
                    .AddOperationTransformer(TagOperation)
                    .AddOperationTransformer(DeclarePathParameters)
                    .AddOperationTransformer(DescribeListParameters)
                    .AddOperationTransformer(DescribeListLimits)
                    .AddOperationTransformer(DescribeQueryRules)
                    .AddOperationTransformer(DescribeIdempotency)
                    .AddOperationTransformer(DescribeResponseHeaders)
                    .AddOperationTransformer(AllowAnonymousCaller)
                    .AddSchemaTransformer(DescribeEnumValues)
                    .AddSchemaTransformer(DescribeRequestRules)
                    .AddDocumentTransformer(ListTags)
                    .AddDocumentTransformer(RequireBearerToken)
                    .AddDocumentTransformer(DescribeProblemDetails)
                    .AddDocumentTransformer(DescribePermissions)
                    .AddDocumentTransformer(DescribeEntitlementKeys)
                    .AddDocumentTransformer(DescribeDiscriminators)
                    .AddDocumentTransformer(DescribeAuditOperations)
                    .AddDocumentTransformer(DescribeNotificationCatalog)
                    .AddDocumentTransformer(DescribeReservedSlugs)
                    .AddDocumentTransformer(NameEnumMembers);
            });

    // A nullable enum, such as MemberRole?, gets the schema name of its enum, MemberRole, so the two schemas would share one name, and the
    // one written last would win: the enum would refer to itself. A nullable enum so has no schema of its own; DescribeEnumValues writes
    // it in its field, as a reference to the enum's schema that may be null.
    private static string? NameSchema(JsonTypeInfo type) =>
        Nullable.GetUnderlyingType(type.Type) is { IsEnum: true } ? null : OpenApiOptions.CreateDefaultSchemaReferenceId(type);

    // N7e: an endpoint is a method with the action's name, so the method's name is the operation id.
    private static Task NameOperation(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        operation.OperationId ??= context.Description.ActionDescriptor.EndpointMetadata.OfType<MethodInfo>().FirstOrDefault()?.Name;
        return Task.CompletedTask;
    }

    // N7d, N8: an operation's one tag is the folder of its endpoints below the module's Api project, its audience and its resource
    // (Platform/Tenants), so the API reference and a generated client group the operations as the folders do, never by a class name.
    private static Task TagOperation(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        if (TagOf(context.Description.ActionDescriptor.EndpointMetadata.OfType<MethodInfo>().FirstOrDefault()?.DeclaringType) is { } tag)
        {
            operation.Tags = new HashSet<OpenApiTagReference> { new(tag, context.Document) };
        }

        return Task.CompletedTask;
    }

    // The namespace {Module}.Api.{Audience}.{Resource} of an endpoint class, which follows its folder (IDE0130), gives
    // {Audience}/{Resource}. A lambda's method sits in a closure type inside the class.
    private static string? TagOf(Type? type)
    {
        while (type?.DeclaringType is { } outer)
        {
            type = outer;
        }

        var project = type?.Assembly.GetName().Name;
        return type?.Namespace is { } name && project is not null && name.StartsWith($"{project}.", StringComparison.Ordinal)
            ? name[(project.Length + 1)..].Replace('.', '/')
            : null;
    }

    // The document lists each tag its operations use once, in ordinal order, in place of the class names the generator collected.
    private static Task ListTags(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        var used = document.Paths.Values
            .SelectMany(path => path.Operations ?? [])
            .SelectMany(operation => operation.Value.Tags ?? new HashSet<OpenApiTagReference>())
            .Select(tag => tag.Name)
            .OfType<string>()
            .Distinct()
            .Order(StringComparer.Ordinal);
        document.Tags = new HashSet<OpenApiTag>(used.Select(name => new OpenApiTag { Name = name }));
        return Task.CompletedTask;
    }

    // OpenAPI 3.1, "Path Templating": each parameter in a path is a declared path parameter. A route group's parameter, such as the
    // tenant's {tenantId} (T1), reaches no endpoint method, so the document would leave it out. The description's path has lost the
    // route constraints; the endpoint's route diagnostics metadata keeps the route as it was mapped, so {tenantId:guid} is a uuid.
    private static Task DeclarePathParameters(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        var route = RoutePatternFactory.Parse(context.Description.ActionDescriptor.EndpointMetadata.OfType<IRouteDiagnosticsMetadata>().Single().Route);
        foreach (var parameter in route.Parameters.Where(parameter => operation.Parameters?.Any(declared => declared.Name == parameter.Name) != true))
        {
            operation.Parameters ??= [];
            operation.Parameters.Add(new OpenApiParameter
            {
                Name = parameter.Name,
                In = ParameterLocation.Path,
                Required = true,
                Schema = parameter.ParameterPolicies.Any(policy => policy.Content == "guid")
                    ? new OpenApiSchema { Type = JsonSchemaType.String, Format = "uuid" }
                    : new OpenApiSchema { Type = JsonSchemaType.String },
            });
        }

        return Task.CompletedTask;
    }

    // K5: the sort and each filter of a list are enums, so a generated client knows their values; a filter of several values is an array
    // of its enum. Their parameter types bind any text,
    // which ListRequest and ListFilter check, so the document would call them strings. A sort's values are the JSON names the check
    // accepts. A filter takes the enum of its response (N7h), so it refers to that enum's schema, and a client has one type for both (N11e).
    // A filter of an enum in its endpoint's folder, which no response holds (`billing` of ListTenants), adds that enum's schema itself.
    private static async Task DescribeListParameters(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        foreach (var description in context.Description.ParameterDescriptions)
        {
            var declared = Nullable.GetUnderlyingType(description.Type) ?? description.Type;
            var type = declared.IsArray ? declared.GetElementType()! : declared;
            if (!type.IsGenericType || operation.Parameters?.SingleOrDefault(parameter => parameter.Name == description.Name) is not OpenApiParameter parameter)
            {
                continue;
            }

            var values = type.GetGenericArguments()[0];
            if (type.GetGenericTypeDefinition() == typeof(ListSort<>))
            {
                var names = (IReadOnlyList<string>)typeof(ListSort).GetMethod(nameof(ListSort.ValuesOf))!.MakeGenericMethod(values).Invoke(null, null)!;
                parameter.Schema = new OpenApiSchema { Type = JsonSchemaType.String, Enum = [.. names.Select(value => JsonValue.Create(value))] };
                continue;
            }

            if (type.GetGenericTypeDefinition() != typeof(ListFilter<>))
            {
                continue;
            }

            if (context.Document?.Components?.Schemas?.ContainsKey(values.Name) != true)
            {
                context.Document?.AddComponent(values.Name, await context.GetOrCreateSchemaAsync(values, cancellationToken: cancellationToken));
            }

            if (declared.IsArray)
            {
                // Step 37b: a filter of several values, sent as the parameter once for each value: the default of a query parameter
                // (OpenAPI 3.1, "form" style, exploded).
                parameter.Schema = new OpenApiSchema { Type = JsonSchemaType.Array, Items = new OpenApiSchemaReference(values.Name, context.Document) };
            }
            else
            {
                parameter.Schema = new OpenApiSchemaReference(values.Name, context.Document);
            }
        }
    }

    // K5: the limits of a list's query, from the constants that PageRequest, CursorRequest and ListRequest check. A parameter is found
    // by its name, as the list contract names it. The search is trimmed before its length is counted.
    private static Task DescribeListLimits(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        foreach (var parameter in (operation.Parameters ?? []).Where(parameter => parameter.In == ParameterLocation.Query).OfType<OpenApiParameter>())
        {
            if (parameter.Schema is not OpenApiSchema schema)
            {
                continue;
            }

            switch (parameter.Name)
            {
                case "page":
                    schema.Minimum = Number(PageRequest.FirstPage);
                    break;
                case "pageSize":
                    schema.Minimum = Number(PageRequest.MinPageSize);
                    schema.Maximum = Number(PageRequest.MaxPageSize);
                    break;
                case "limit":
                    schema.Minimum = Number(CursorRequest.MinLimit);
                    schema.Maximum = Number(CursorRequest.MaxLimit);
                    break;
                case "q":
                    schema.MaxLength = ListRequest.SearchMaxLength;
                    parameter.Description = "The search. The API trims it before it counts its length.";
                    break;
            }
        }

        return Task.CompletedTask;
    }

    // I1 and I2: an idempotent operation requires its key.
    private static Task DescribeIdempotency(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        if (!context.Description.ActionDescriptor.EndpointMetadata.OfType<IdempotencyKeyRequired>().Any())
        {
            return Task.CompletedTask;
        }

        operation.Parameters ??= [];
        operation.Parameters.Add(new OpenApiParameter
        {
            Name = IdempotencyMiddleware.Header,
            In = ParameterLocation.Header,
            Required = true,
            Schema = new OpenApiSchema { Type = JsonSchemaType.String, MinLength = 1, MaxLength = IdempotencyMiddleware.MaxLength, Pattern = IdempotencyMiddleware.Pattern },
        });
        return Task.CompletedTask;
    }

    // The response headers an operation's metadata makes the host send, from the one map (ResponseHeaders). Each header
    // is declared on the answers that carry it.
    private static Task DescribeResponseHeaders(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        foreach (var header in ResponseHeaders.SentBy(context.Description.ActionDescriptor.EndpointMetadata))
        {
            HeaderDescriptions[header](operation);
        }

        return Task.CompletedTask;
    }

    // I5: each answer an idempotent operation can replay may carry Idempotent-Replayed: true.
    private static void DescribeReplayed(OpenApiOperation operation)
    {
        foreach (var (status, answer) in operation.Responses ?? [])
        {
            if (!NeverReplayed.Contains(status) && answer is OpenApiResponse response)
            {
                response.Headers ??= new Dictionary<string, IOpenApiHeader>();
                response.Headers[IdempotencyExecutor.ReplayedHeader] = new OpenApiHeader
                {
                    Description = "true when the answer replays the saved answer of an earlier request with the same key; absent otherwise.",
                    Schema = new OpenApiSchema { Type = JsonSchemaType.String, Enum = [JsonValue.Create("true")] },
                };
            }
        }
    }

    // RFC 9110, section 10.2.2: where a GET reads the resource an endpoint creates, its 201 names the resource in Location
    // (ResultEndpointFilter).
    private static void DescribeLocation(OpenApiOperation operation)
    {
        if (operation.Responses?.GetValueOrDefault(StatusCodes.Status201Created.ToString(CultureInfo.InvariantCulture)) is OpenApiResponse created)
        {
            created.Headers ??= new Dictionary<string, IOpenApiHeader>();
            created.Headers[HeaderNames.Location] = new OpenApiHeader
            {
                Description = "The address of the new resource, where a GET reads it.",
                Required = true,
                Schema = new OpenApiSchema { Type = JsonSchemaType.String, Format = "uri-reference" },
            };
        }
    }

    // RFC 9110, section 10.2.3: the rate limiter answers 429 with Retry-After, the seconds to wait (UserRateLimiting). Each operation
    // it covers declares the header on its 429. A 429 of a handler, such as the daily limit of invitations, sends none, so the header is
    // not required.
    private static void DescribeRetryAfter(OpenApiOperation operation)
    {
        if (operation.Responses?.GetValueOrDefault(StatusCodes.Status429TooManyRequests.ToString(CultureInfo.InvariantCulture)) is OpenApiResponse rejected)
        {
            rejected.Headers ??= new Dictionary<string, IOpenApiHeader>();
            rejected.Headers[HeaderNames.RetryAfter] = new OpenApiHeader
            {
                Description = "The seconds to wait before the next request, when the rate limiter refused this one.",
                Schema = new OpenApiSchema { Type = JsonSchemaType.Integer, Minimum = Number(0) },
            };
        }
    }

    // Decision 1 of audit fix 09: the validators are the one source of a request's limits. The command X of a request XRequest carries
    // the request's fields under the same names (K5), so the rules of X's validator describe XRequest. The validator's descriptor lists
    // its rules: a length rule gives minLength and maxLength, an email rule format email, and a regex rule the pattern, where ECMAScript
    // reads the regex as .NET does. The generator marks a field required from the request's constructor, and no request body takes a
    // number, so no rule is a range. Any other rule, such as a predicate (Must) or the time zone's regex, stays out of the document, and
    // OpenApiContractTests lists each one, so a new kind fails until someone decides how the document shows it.
    private static Task DescribeRequestRules(OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken cancellationToken)
    {
        if (!RequestValidators.TryGetValue(context.JsonTypeInfo.Type.Name, out var validatorType))
        {
            return Task.CompletedTask;
        }

        var validator = (IValidator)ActivatorUtilities.CreateInstance(context.ApplicationServices, validatorType);
        foreach (var member in validator.CreateDescriptor().GetMembersWithValidators())
        {
            var name = JsonNamingPolicy.CamelCase.ConvertName(member.Key);
            if (schema.Properties?.TryGetValue(name, out var property) != true || property is not OpenApiSchema field)
            {
                continue;
            }

            foreach (var (rule, _) in member)
            {
                DescribeRule(field, rule);
            }
        }

        return Task.CompletedTask;
    }

    // Decision 1 of audit fix 09, for a query: the rules of XQuery's validator describe the query parameters of the operation X, each
    // found by its name, as the query's property in camel case (step r13).
    private static Task DescribeQueryRules(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        if (operation.OperationId is not { } id || !QueryValidators.TryGetValue(id, out var validatorType))
        {
            return Task.CompletedTask;
        }

        var parameters = (operation.Parameters ?? []).Where(parameter => parameter.In == ParameterLocation.Query).OfType<OpenApiParameter>().ToList();
        var validator = (IValidator)ActivatorUtilities.CreateInstance(context.ApplicationServices, validatorType);
        foreach (var member in validator.CreateDescriptor().GetMembersWithValidators())
        {
            var name = JsonNamingPolicy.CamelCase.ConvertName(member.Key);
            if (parameters.SingleOrDefault(parameter => parameter.Name == name)?.Schema is not OpenApiSchema field)
            {
                continue;
            }

            foreach (var (rule, _) in member)
            {
                DescribeRule(field, rule);
            }
        }

        return Task.CompletedTask;
    }

    // A length rule gives minLength and maxLength, an email rule format email, and a regex rule the pattern, where ECMAScript reads the
    // regex as .NET does. Any other rule stays out of the document.
    private static void DescribeRule(OpenApiSchema field, IPropertyValidator rule)
    {
        switch (rule)
        {
            case ILengthValidator length:
                field.MinLength = length.Min > 0 ? length.Min : field.MinLength;
                field.MaxLength = length.Max >= 0 ? length.Max : field.MaxLength;
                break;
            case IEmailValidator:
                field.Format = "email";
                break;
            case IRegularExpressionValidator regex when !NotEcmaScript().IsMatch(regex.Expression):
                field.Pattern = regex.Expression;
                break;
        }
    }

    // The validators of the messages whose names end with the role, a command or a query (N8).
    private static IEnumerable<Type> ValidatorsOf(string role) =>
        AssembliesThatReachSharedKernel
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type is { IsAbstract: false, BaseType.IsGenericType: true } && type.BaseType.GetGenericTypeDefinition() == typeof(AbstractValidator<>))
            .Where(type => type.BaseType!.GetGenericArguments()[0].Name.EndsWith(role, StringComparison.Ordinal));

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    // A pattern of the document is an ECMAScript regex (OpenAPI 3.1, JSON Schema Validation, section 6.3.3). The anchors \A, \Z and \z
    // have no ECMAScript form, so a regex with one is no pattern. A lookbehind, (?<= or (?<!, is left out too: ECMAScript has it only
    // since ES2018, and an older engine refuses it (the maintainer's decision 3 after audit fix 09). Only the text is checked: a regex
    // option, such as IgnoreCase, does not reach the document, so a rule with one would need its own decision.
    [GeneratedRegex(@"\\[AZz]|\(\?<[=!]")]
    private static partial Regex NotEcmaScript();

    // The generator knows the values of the default enum converter only. An enum with a converter of its own, such as Language and
    // MemberRole, which read an exact name only (ExactNameEnumConverter), would so have a schema without values, and a nullable field of
    // it no schema at all. So the schema is a string with the JSON names, the names the converter reads, and a nullable field refers to
    // the schema and may be null. A nullable field of an enum of the default converter lists the values and null in place; it refers to
    // the schema too, so the field and the schema have one list of values. OpenApiContractTests fails for a field that holds a language
    // and does not refer to the schema Language.
    private static async Task DescribeEnumValues(OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken cancellationToken)
    {
        var type = context.JsonTypeInfo.Type;
        if (type.IsEnum)
        {
            // Every enum is a string on the wire, so its schema says so (N11f); the generator leaves the type out of an enum it lists.
            schema.Type = JsonSchemaType.String;
            if (schema.Enum is null)
            {
                var values = (IReadOnlyList<string>)typeof(ListFilter).GetMethod(nameof(ListFilter.ValuesOf))!
                    .MakeGenericMethod(type).Invoke(null, null)!;
                schema.Enum = [.. values.Select(value => (JsonNode)JsonValue.Create(value))];
            }
        }
        else if (Nullable.GetUnderlyingType(type) is { IsEnum: true } underlying && schema.OneOf is null)
        {
            // The values and null that the default converter lists in place would have no member names (NameEnumMembers).
            schema.Type = null;
            schema.Enum = null;
            schema.OneOf =
            [
                new OpenApiSchema { Type = JsonSchemaType.Null },
                await context.GetOrCreateSchemaAsync(underlying, cancellationToken: cancellationToken),
            ];
        }
    }

    // A5: a public route of /v1, such as the terms version in force, needs no token, so its operation sets the document's requirement
    // aside with an empty one (OpenAPI 3.1, "Security Requirement Object"). Every other operation keeps it.
    private static Task AllowAnonymousCaller(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        if (context.Description.ActionDescriptor.EndpointMetadata.OfType<IAllowAnonymous>().Any())
        {
            operation.Security = [];
        }

        return Task.CompletedTask;
    }

    // A5: every /v1 route but a public one is signed-in only or requires a permission, so it needs a bearer token from the identity
    // provider. The other anonymous routes, the document and the API reference, are outside /v1 and so outside the document
    // (OpenApiContractTests).
    private static Task RequireBearerToken(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        document.Components.SecuritySchemes[BearerScheme] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
            Description = "A session token of the identity provider, in the Authorization header.",
        };
        document.Security = [new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference(BearerScheme, document)] = [] }];
        return Task.CompletedTask;
    }

    // K5: every error answer is Problem Details (ResultResponses) with a code. The host adds four members to its schema: the code, one
    // of the one enum of error codes; the field codes of a request that failed validation, an enum too; the trace id; and the tenants an
    // error is about, which only some errors name. The enums are
    // schemas of their own, so a generated client has a type for each and can check that a screen has a text for every code. Every
    // answer carries the code and the trace id, so both are required; the field codes and the tenants may be absent, so a client reads
    // them as may be null. Every operation also declares Problem Details as its default answer, for a status it does not list, such as
    // 405, 408, 413, 415 or 500 (Problems).
    private static Task DescribeProblemDetails(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        if (document.Components?.Schemas?.TryGetValue(nameof(ProblemDetails), out var found) != true || found is not OpenApiSchema problem)
        {
            return Task.CompletedTask;
        }

        document.Components.Schemas[nameof(ErrorCode)] = EnumSchema(
            DeclaredErrorCodes, "The error's code, area.reason. A client shows its own text for it, never the English detail.");
        document.Components.Schemas[nameof(FieldErrorCode)] = EnumSchema(Problems.FieldCodes, "Why one field of a request failed validation.");

        problem.Properties ??= new Dictionary<string, IOpenApiSchema>();
        problem.Properties[Problems.CodeMember] = new OpenApiSchemaReference(nameof(ErrorCode), document);
        problem.Properties[Problems.ErrorsMember] = new OpenApiSchema
        {
            Type = JsonSchemaType.Object | JsonSchemaType.Null,
            AdditionalProperties = new OpenApiSchema { Type = JsonSchemaType.Array, Items = new OpenApiSchemaReference(nameof(FieldErrorCode), document) },
            Description = "The field codes for each field of a request that failed validation, by the field's JSON name.",
        };
        problem.Properties[Problems.TraceIdMember] = new OpenApiSchema
        {
            Type = JsonSchemaType.String,
            Description = "The trace id of the request, for the logs.",
        };
        problem.Properties[Problems.TenantIdsMember] = new OpenApiSchema
        {
            Type = JsonSchemaType.Array | JsonSchemaType.Null,
            Items = new OpenApiSchema { Type = JsonSchemaType.String, Format = "uuid" },
            Description = "The tenants the error is about, when a client needs them to act, such as the tenants a user is the last Owner of.",
        };
        problem.Properties[Problems.EntitlementMember] = new OpenApiSchema
        {
            Type = JsonSchemaType.String | JsonSchemaType.Null,
            Description = "The entitlement key the error is about: the feature that is off, or the limit that is reached.",
        };
        problem.Properties[Problems.TermsVersionIdMember] = new OpenApiSchema
        {
            Type = JsonSchemaType.String | JsonSchemaType.Null,
            Format = "uuid",
            Description = "The terms version the error is about: the version the person must accept before they go on.",
        };
        // A member's entitlements are a map of each key to its effective value: a feature's state, a limit's number, or null for an
        // unlimited limit (docs/flows/plans-and-entitlements.md). The value has no C# type of one kind, so the document states its kinds.
        if (document.Components.Schemas.TryGetValue("MyTenantDetailResponse", out var myTenant)
            && myTenant.Properties?.TryGetValue("entitlements", out var entitlements) == true
            && entitlements is OpenApiSchema map)
        {
            map.AdditionalProperties = new OpenApiSchema
            {
                Type = JsonSchemaType.Boolean | JsonSchemaType.Integer | JsonSchemaType.Null,
                Description = "A feature's state, a limit's number, or null for an unlimited limit.",
            };
        }

        problem.Required ??= new HashSet<string>();
        problem.Required.Add(Problems.CodeMember);
        problem.Required.Add(Problems.TraceIdMember);

        foreach (var (_, operation) in document.Paths.Values.SelectMany(path => path.Operations ?? []))
        {
            operation.Responses ??= [];
            operation.Responses["default"] = new OpenApiResponse
            {
                Description = "Any other error answer.",
                Content = new Dictionary<string, OpenApiMediaType>
                {
                    ["application/problem+json"] = new() { Schema = new OpenApiSchemaReference(nameof(ProblemDetails), document) },
                },
            };
        }

        return Task.CompletedTask;
    }

    private static List<Assembly> FindAssembliesThatReachSharedKernel()
    {
        var kernel = typeof(ErrorCode).Assembly.GetName().Name;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Queue<Assembly>([typeof(OpenApiContract).Assembly]);
        var found = new List<Assembly>();
        while (pending.TryDequeue(out var assembly))
        {
            if (!seen.Add(assembly.GetName().Name!))
            {
                continue;
            }

            found.Add(assembly);
            foreach (var referenced in assembly.GetReferencedAssemblies().Where(name => !seen.Contains(name.Name!)).Select(Assembly.Load))
            {
                if (referenced.GetName().Name == kernel || referenced.GetReferencedAssemblies().Any(name => name.Name == kernel))
                {
                    pending.Enqueue(referenced);
                }
            }
        }

        return found;
    }

    // N8: a command is named {Action}Command, and the request that carries it {Action}Request.
    private static string RequestOf(Type command) =>
        $"{(command.Name.EndsWith("Command", StringComparison.Ordinal) ? command.Name[..^"Command".Length] : command.Name)}Request";

    // The operations of both audit logs are one enum in the document, so a client has a type for them and hears of a new one. A
    // response keeps the operation as a string, so each field that holds one, a field named operation, refers to the enum
    // (AuditEntryResponse.operation). A shape of the details keeps its own operation as the value of its discriminator, so a client
    // narrows the details by it. OpenApiContractTests checks both.
    private static Task DescribeAuditOperations(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        if (document.Components?.Schemas is not { } schemas)
        {
            return Task.CompletedTask;
        }

        schemas[AuditOperationSchema] = EnumSchema(DeclaredAuditOperations, "The operation of an audit entry, area.action.");
        var shapes = DiscriminatedShapes(schemas).ToHashSet(StringComparer.Ordinal);
        foreach (var schema in schemas
            .Where(schema => !shapes.Contains(schema.Key))
            .Select(schema => schema.Value)
            .OfType<OpenApiSchema>()
            .Where(schema => schema.Properties?.ContainsKey(OperationMember) == true))
        {
            schema.Properties![OperationMember] = new OpenApiSchemaReference(AuditOperationSchema, document);
        }

        return Task.CompletedTask;
    }

    // The notification types are one enum in the document (U1), so a client has a type for each and hears of a new one. A response keeps
    // its type as a string, so the field type of NotificationResponse refers to the enum. OpenApiContractTests checks it.
    private static Task DescribeNotificationCatalog(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        if (document.Components?.Schemas is not { } schemas)
        {
            return Task.CompletedTask;
        }

        schemas[NotificationTypeSchema] = EnumSchema(DeclaredNotificationTypes, "The type of a notification, area.event.");
        if (schemas.TryGetValue(NotificationResponseSchema, out var response) && response is OpenApiSchema { Properties: { } properties } && properties.ContainsKey(TypeMember))
        {
            properties[TypeMember] = new OpenApiSchemaReference(NotificationTypeSchema, document);
        }

        return Task.CompletedTask;
    }

    // The tenant web's top-level routes share the path with tenant slugs, so the web checks its routes against the reserved slugs. They are
    // one enum in the document, which no field refers to: a slug stays a string, and CreateTenant refuses a reserved one (slug_reserved).
    private static Task DescribeReservedSlugs(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        if (document.Components?.Schemas is { } schemas)
        {
            schemas[ReservedSlugSchema] = EnumSchema(DeclaredReservedSlugs, "A slug that no tenant may take, because the tenant web has or may add a route of that name.");
        }

        return Task.CompletedTask;
    }

    private static System.Collections.IEnumerable NotificationCatalogValues(string field) =>
        AssembliesThatReachSharedKernel.SelectMany(assembly => assembly.GetTypes())
            .Where(type => type is { IsAbstract: true, IsSealed: true, Name: NotificationCatalogClass })
            .Select(type => (System.Collections.IEnumerable)type.GetField(field, BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!)
            .Single();

    // A polymorphic response (AuditDetailsResponse) has a discriminator, which System.Text.Json writes into each of its shapes. .NET names
    // the schema of a shape after the base type and the shape (AuditDetailsResponseTenantRenamedDetailsResponse); here it takes the
    // shape's own name, as every other schema does (N7t). The discriminator is always on the wire, so each shape requires it.
    private static Task DescribeDiscriminators(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        if (document.Components?.Schemas is not { } schemas)
        {
            return Task.CompletedTask;
        }

        var polymorphic = schemas
            .Where(schema => schema.Value is OpenApiSchema { Discriminator.Mapping: not null, AnyOf: not null })
            .Select(schema => (Name: schema.Key, Schema: (OpenApiSchema)schema.Value))
            .ToList();
        foreach (var (baseName, schema) in polymorphic)
        {
            var mapping = schema.Discriminator!.Mapping!;
            foreach (var (value, reference) in mapping.ToList())
            {
                var oldName = reference.Reference.Id!;
                var name = oldName.StartsWith(baseName, StringComparison.Ordinal) ? oldName[baseName.Length..] : oldName;
                var shape = (OpenApiSchema)schemas[oldName];
                schemas.Remove(oldName);
                schemas[name] = shape;
                shape.Required ??= new HashSet<string>(StringComparer.Ordinal);
                shape.Required.Add(schema.Discriminator.PropertyName!);

                var renamed = new OpenApiSchemaReference(name, document);
                mapping[value] = renamed;
                var index = schema.AnyOf!.IndexOf(schema.AnyOf.OfType<OpenApiSchemaReference>().Single(found => found.Reference.Id == oldName));
                schema.AnyOf[index] = renamed;
            }
        }

        return Task.CompletedTask;
    }

    // The names of the schemas that a discriminator maps to.
    private static IEnumerable<string> DiscriminatedShapes(IDictionary<string, IOpenApiSchema> schemas) =>
        schemas.Values
            .OfType<OpenApiSchema>()
            .SelectMany(schema => schema.Discriminator?.Mapping?.Values ?? [])
            .Select(reference => reference.Reference.Id!);

    // The web shows an action only when the member's permissions hold its name (docs/flows/what-the-screens-read.md). The names are one
    // enum in the document, every constant of the permission list (Permissions), so a generated client has a type for them. A response keeps
    // the names as strings, so each field that holds them, a field named permissions, refers to the enum. OpenApiContractTests checks both.
    private static Task DescribePermissions(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        if (document.Components?.Schemas is not { } schemas)
        {
            return Task.CompletedTask;
        }

        schemas[PermissionSchema] = EnumSchema(ListedPermissions, "A name of the permission list. Every endpoint checks its own permission.");
        foreach (var schema in schemas.Values.OfType<OpenApiSchema>().Where(schema => schema.Properties?.ContainsKey(PermissionsMember) == true))
        {
            schema.Properties![PermissionsMember] = new OpenApiSchema
            {
                Type = JsonSchemaType.Array,
                Items = new OpenApiSchemaReference(PermissionSchema, document),
            };
        }

        return Task.CompletedTask;
    }

    // The platform shows every key of the entitlement list, with its kind, also for a plan that has no value for it (E1, E3). The keys
    // are two enums in the document, the features and the limits, so a generated client has the list and each key's kind. A key stays
    // a string in every request and response: a map is by key, and a client that knows fewer keys still reads the answer.
    private static Task DescribeEntitlementKeys(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        if (document.Components?.Schemas is not { } schemas)
        {
            return Task.CompletedTask;
        }

        schemas[FeatureKeySchema] = EnumSchema(KeysOf(typeof(Features)), "A feature key of the entitlement list: on or off.");
        schemas[LimitKeySchema] = EnumSchema(KeysOf(typeof(Limits)), "A limit key of the entitlement list: a number of 0 or more, or unlimited.");
        return Task.CompletedTask;

        // The keys in the order of their list (E1), which the platform's editor keeps.
        static List<string> KeysOf(Type keys) =>
        [
            .. keys.GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(field => field.IsLiteral)
                .Select(field => (string)field.GetRawConstantValue()!),
        ];
    }

    private static OpenApiSchema EnumSchema(IReadOnlyList<string> values, string description) =>
        new() { Type = JsonSchemaType.String, Enum = [.. values.Select(value => (JsonNode)JsonValue.Create(value))], Description = description };

    // N11z: a generated client names each member of an enum. Without names, it joins the letters of the value: server.error becomes
    // servererror. So every enum of the document gets x-enumNames, one name for each value, from one rule (MemberName). The enums come
    // from the schema transformers and from the operation and document transformers before this one, so this one runs last and reads
    // the whole document: the components, and each operation's parameters, bodies and answers.
    private static Task NameEnumMembers(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        var operations = document.Paths.Values.SelectMany(path => path.Operations ?? []).Select(operation => operation.Value).ToList();
        var answers = operations.SelectMany(operation => operation.Responses?.Values.AsEnumerable() ?? []).ToList();
        var roots = (document.Components?.Schemas?.Values ?? [])
            .Concat(operations.SelectMany(operation => operation.Parameters ?? []).Select(parameter => parameter.Schema))
            .Concat(operations.SelectMany(operation => operation.RequestBody?.Content?.Values ?? []).Select(media => media.Schema))
            .Concat(answers.SelectMany(answer => answer.Content?.Values ?? []).Select(media => media.Schema))
            .Concat(answers.SelectMany(answer => answer.Headers?.Values ?? []).Select(header => header.Schema));
        foreach (var schema in roots.SelectMany(SchemasIn).Where(schema => schema.Enum is { Count: > 0 }))
        {
            schema.Extensions ??= new Dictionary<string, IOpenApiExtension>();
            schema.Extensions[EnumNamesExtension] = new JsonNodeExtension(
                new JsonArray([.. schema.Enum!.Select(value => (JsonNode)JsonValue.Create(MemberName(value!.GetValue<string>())))]));
        }

        return Task.CompletedTask;
    }

    // A schema and every schema written inside it. A reference is not followed: the schema it names is a component of its own.
    private static IEnumerable<OpenApiSchema> SchemasIn(IOpenApiSchema? schema) =>
        schema is not OpenApiSchema found
            ? []
            : new[] { found.Items, found.AdditionalProperties }
                .Concat(found.Properties?.Values ?? [])
                .Concat(found.AllOf ?? [])
                .Concat(found.AnyOf ?? [])
                .Concat(found.OneOf ?? [])
                .SelectMany(SchemasIn)
                .Prepend(found);

    // N11z: the value split on '.', '_' and '-', each part in PascalCase: platform.tenants.invite_owner is PlatformTenantsInviteOwner. A
    // leading '-', a descending sort, is the suffix Descending: -email is EmailDescending.
    private static string MemberName(string value) =>
        string.Concat(value.Split(['.', '_', '-'], StringSplitOptions.RemoveEmptyEntries).Select(part => char.ToUpperInvariant(part[0]) + part[1..]))
        + (value.StartsWith('-') ? "Descending" : string.Empty);
}
