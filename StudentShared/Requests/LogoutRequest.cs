using System.ComponentModel.DataAnnotations;

namespace StudentShared.Requests;

public record LogoutRequest(
    Guid Id,
    [Required] string RefreshToken);
