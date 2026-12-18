using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace StudentApi.Backend.Extensions;

/// <summary>
/// OpenAPI document generation with a Bearer (JWT) security scheme so the
/// generated document/scalar UI knows the API expects an Authorization header.
/// One OpenAPI document is generated per API version (v1, v2).
/// </summary>
public static class OpenApiExtensions
{
    public static void AddOpenApiDocs(this IServiceCollection services)
    {
        AddVersionedDocument(services, "v1");
        AddVersionedDocument(services, "v2");
    }

    private static void AddVersionedDocument(IServiceCollection services, string documentName)
    {
        services.AddOpenApi(documentName, options =>
        {
            // Only include ApiDescriptions that belong to this API version.
            options.ShouldInclude = description => description.GroupName == documentName;

            options.AddDocumentTransformer((document, context, cancellationToken) =>
            {
                var securityScheme = new OpenApiSecurityScheme
                {
                    Name = "Authorization",
                    Type = SecuritySchemeType.Http,

                    Scheme = "Bearer",
                    BearerFormat = "JWT",
                    In = ParameterLocation.Header,
                    Description = "Enter: Bearer {your JWT token}"
                };

                var components = document.Components ??= new OpenApiComponents();
                components.SecuritySchemes = new Dictionary<string, IOpenApiSecurityScheme>
                {
                    ["Bearer"] = securityScheme
                };

                var reference = new OpenApiSecuritySchemeReference("Bearer", document, null);
                document.Security ??= new List<OpenApiSecurityRequirement>();
                document.Security.Add(new OpenApiSecurityRequirement
                {
                    [reference] = new List<string>()
                });

                return Task.CompletedTask;
            });
        });
    }
}
