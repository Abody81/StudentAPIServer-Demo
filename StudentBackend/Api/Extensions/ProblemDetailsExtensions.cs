using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace StudentApi.Backend.Extensions;

public static class ProblemDetailsExtensions
{
    // Central ProblemDetails configuration (RFC 9457) for the unified V2
    // error response contract. Controllers, automatic validation and the
    // middleware handlers all share this customization.
    public static IServiceCollection AddCustomProblemDetails(this IServiceCollection services)
    {
        services.AddProblemDetails(options =>
        {
            options.CustomizeProblemDetails = context =>
            {
                // Activity.Current?.Id is the distributed trace id when present;
                // TraceIdentifier is a per-request fallback.
                var traceId = Activity.Current?.Id ?? context.HttpContext.TraceIdentifier;

                // instance is the request path the error occurred on; the
                // per-request correlation id lives only in traceId below.
                context.ProblemDetails.Instance ??= context.HttpContext.Request.Path.ToString();
                context.ProblemDetails.Extensions["traceId"] = traceId;
            };
        });

        return services;
    }

    // Converts empty-body error responses (routing 404/405, etc.) into
    // ProblemDetails. Responses that already have a body are left untouched.
    public static IApplicationBuilder UseProblemDetailsStatusCodes(this IApplicationBuilder app)
    {
        return app.UseStatusCodePages(async context =>
        {
            var http = context.HttpContext;

            // V2 only: V1 keeps its legacy response contract.
            if (!IsV2Request(http.Request))
            {
                return;
            }

            var problemDetailsService = http.RequestServices.GetRequiredService<IProblemDetailsService>();

            await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
            {
                HttpContext = http,
                ProblemDetails = new ProblemDetails
                {
                    Status = http.Response.StatusCode
                }
            });
        });
    }

    internal static bool IsV2Request(HttpRequest request) =>
        request.Path.StartsWithSegments("/api/v2", StringComparison.OrdinalIgnoreCase) ||
        request.Path.StartsWithSegments("/api/v2.0", StringComparison.OrdinalIgnoreCase);
}
