using System.ComponentModel.DataAnnotations;

namespace StudentShared.Requests;

public record LoginRequest(
    [Required, EmailAddress] string Email,
    [Required] string Password);
