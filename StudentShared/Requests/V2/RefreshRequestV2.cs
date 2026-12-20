using System.ComponentModel.DataAnnotations;

namespace StudentShared.Requests.V2;

public record RefreshRequestV2(
    Guid Id,
    [Required] string RefreshToken);
