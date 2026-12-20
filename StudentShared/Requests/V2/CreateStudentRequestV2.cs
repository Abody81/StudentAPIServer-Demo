namespace StudentShared.Requests.V2;

/// <summary>
/// V2 create-student request. Unlike V1 there is no Role field: the
/// server always assigns the Student role, so a client can never pick
/// any other role through this endpoint.
/// </summary>
public class CreateStudentRequestV2
{
    public string Name { get; set; } = string.Empty;
    public int Age { get; set; }
    public int Grade { get; set; }
    public string Email { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
}
