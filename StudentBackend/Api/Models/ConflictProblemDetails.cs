using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;

namespace StudentBackend.Api.Models;

/// <summary>
/// Documentation schema for a 409 Conflict ProblemDetails response that may
/// include field-keyed validation-style errors as an RFC 9457 extension.
/// </summary>
public sealed class ConflictProblemDetails : ProblemDetails
{
    [JsonPropertyName("errors")]
    public Dictionary<string, string[]>? Errors { get; set; }
}
