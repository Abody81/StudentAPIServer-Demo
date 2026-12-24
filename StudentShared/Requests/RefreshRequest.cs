using System.ComponentModel.DataAnnotations;

namespace StudentShared.Requests;

public record RefreshRequest(
    Guid Id,
    [Required] string RefreshToken);
