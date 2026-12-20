namespace StudentShared.Requests.V1;

public record RefreshRequest(Guid Id, string RefreshToken);
