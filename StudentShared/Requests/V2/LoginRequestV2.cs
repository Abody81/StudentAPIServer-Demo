using System.ComponentModel.DataAnnotations;

namespace StudentShared.Requests.V2;

public record LoginRequestV2(
    [Required, EmailAddress] string Email,
    [Required] string Password);
