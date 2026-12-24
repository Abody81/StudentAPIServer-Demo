using Asp.Versioning;

namespace StudentApi.Backend.Extensions;

public static class ApiVersioningExtensions
{
    public static void AddApiVersioningSupport(this IServiceCollection services)
    {
        services.AddApiVersioning(options =>
        {
            // Public URLs are explicitly versioned (/api/v1, /api/v1.0), so
            // read the version from the URL segment only.
            options.ApiVersionReader = new UrlSegmentApiVersionReader();

            // Requests without a version are not assumed to be a specific API
            // version. The default still points at the current API version.
            options.DefaultApiVersion = new ApiVersion(1, 0);
            options.AssumeDefaultVersionWhenUnspecified = false;
            options.ReportApiVersions = true;
        })
        // Required for controller-based APIs: registers the application
        // model provider that reads [ApiVersion] from controllers (AV0013).
        .AddMvc()
        .AddApiExplorer(options =>
        {
            // Group versions as "v1", "v1.1", ... so they match OpenAPI
            // document names and Scalar document routes.
            options.GroupNameFormat = "'v'VVV";

            // Replace the {version} route parameter with the real version
            // in generated docs (e.g. /api/v1/Students instead of
            // /api/v{version}/Students).
            options.SubstituteApiVersionInUrl = true;
        });
    }
}
