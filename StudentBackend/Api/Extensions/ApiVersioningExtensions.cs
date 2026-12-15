using Asp.Versioning;

namespace StudentApi.Backend.Extensions;

public static class ApiVersioningExtensions
{
    public static void AddApiVersioningSupport(this IServiceCollection services)
    {
        services.AddApiVersioning(options =>
        {
           // Keep existing unversioned V1 routes working. Requests without
           // an explicit API version use 1.0 instead of being rejected.
            options.DefaultApiVersion = new ApiVersion(1, 0);
            options.AssumeDefaultVersionWhenUnspecified = true;     
            options.ReportApiVersions = true;
            
            options.Policies.Deprecate(1.0)
            .Effective(2026, 12, 14);   // when v1 became deprecated

            options.Policies.Sunset(1.0)
            .Effective(2027, 12, 1);
        })
        // Required for controller-based APIs: registers the application
        // model provider that reads [ApiVersion] from controllers (AV0013).
        .AddMvc();
    }
}
