using System.ComponentModel.DataAnnotations;

namespace StudentShared.Requests;

public class UpdateStudentRequest
{
    [Required]
    public string Name { get; set; } = string.Empty;

    [Range(0, 5)]
    public int Age { get; set; }

    [Range(0, 100)]
    public int Grade { get; set; }
}
