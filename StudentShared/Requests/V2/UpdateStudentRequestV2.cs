using System.ComponentModel.DataAnnotations;

namespace StudentShared.Requests.V2;

public class UpdateStudentRequestV2
{
    [Required]
    public string Name { get; set; } = string.Empty;

    [Range(0, 5)]
    public int Age { get; set; }

    [Range(0, 100)]
    public int Grade { get; set; }
}
