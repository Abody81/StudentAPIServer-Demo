using System.ComponentModel.DataAnnotations;

namespace StudentShared.Requests;

/// <summary>
/// Create-student request. There is no Role field: the server always
/// assigns the Student role, so a client can never pick any other role
/// through this endpoint.
/// </summary>
public class CreateStudentRequest
{
    [Required]
    public string Name { get; set; } = string.Empty;

    [Range(0, 5)]
    public int Age { get; set; }

    [Range(0, 100)]
    public int Grade { get; set; }

    [Required]
    [EmailAddress]
    public string Email { get; set; } = string.Empty;

    [Required]
    public string Password { get; set; } = string.Empty;
}
