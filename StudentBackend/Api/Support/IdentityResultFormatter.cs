using Microsoft.AspNetCore.Identity;

namespace StudentBackend.Api.Support;

/// <summary>
/// One-line summaries of <see cref="IdentityResult"/> failures for audit
/// logs. Error codes and descriptions only - never credentials or tokens.
/// </summary>
public static class IdentityResultFormatter
{
    public static string ToErrorSummary(this IdentityResult result) =>
        string.Join("; ",
            result.Errors.Select(error => $"{error.Code}: {error.Description}"));
}
