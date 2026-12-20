using System.ComponentModel.DataAnnotations;

namespace StudentShared.Requests.V2;

public record LogoutRequestV2(
    Guid Id,
    [Required] string RefreshToken);
