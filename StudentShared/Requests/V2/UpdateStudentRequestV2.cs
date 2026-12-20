namespace StudentShared.Requests.V2;

public class UpdateStudentRequestV2
{
    public string Name { get; set; } = string.Empty;
    public int Age { get; set; }
    public int Grade { get; set; }
}
