namespace StudentShared.Requests.V1;

public record LogoutRequest(Guid Id, string RefreshToken);
