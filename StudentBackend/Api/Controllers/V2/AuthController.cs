using Asp.Versioning;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using StudentApi.Backend.Settings;
using StudentBackend.Infrastructure;
using StudentShared.Requests;
using StudentShared.Responses;

namespace StudentBackend.Api.Controllers.V2;

[ApiVersion("2.0")]
[ApiController]
[Route("api/v{version:apiVersion}/auth")]
public class AuthController(UserManager<AppUser> userManager, IOptions<JwtSettings> jwtSettings,
ILogger<AuthController> logger) : ControllerBase
{
    private readonly JwtSettings _jwt = jwtSettings.Value;

    private static string GenerateRefreshToken()
    {
        var bytes = new byte[64];
        using var rng = RandomNumberGenerator.Create();
        rng.GetBytes(bytes);
        return Convert.ToBase64String(bytes);
    }

    private static string MaskEmail(string email)
    {
        var at = email.IndexOf('@');
        if (at <= 0) return "***";   // no '@' or no local part

        // local part of 3 chars or fewer: show stars only
        if (at <= 3)
            return string.Concat("***".AsSpan(), email.AsSpan(at));

        // keep the first 2 chars, then one '*' per remaining local char
        return string.Create(email.Length, (email, at), static (span, state) =>
        {
            var (src, atIdx) = state;
            src.AsSpan(0, 2).CopyTo(span);          // "al"
            span.Slice(2, atIdx - 2).Fill('*');     // "******"
            src.AsSpan(atIdx).CopyTo(span[atIdx..]); // "@gmail.com"
        });
    }

    [HttpPost("login")]
    [EnableRateLimiting("AuthLimiter")]
    public async Task<ActionResult<LoginResponse>> Login([FromBody] LoginRequest request)
    {
        var ip = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";

        var user = await userManager.FindByEmailAsync(request.Email);

        if (user == null)
        {
            logger.LogWarning("Login FAILED: unknown email {MaskedEmail} from {IP}", MaskEmail(request.Email), ip);
            return Unauthorized("Invalid credentials");
        }

        // Identity's password hasher does the verification here: the seeder
        // hashes through UserManager.
        if (!await userManager.CheckPasswordAsync(user, request.Password))
        {
            logger.LogWarning("Login FAILED: invalid password for user {UserId} ({MaskedEmail}) from {IP}",
                user.Id, MaskEmail(user.Email ?? request.Email), ip);
            return Unauthorized("Invalid credentials");
        }

        // Issue the pair only if the refresh state is actually persisted:
        // handing out a token the database never saved would make the very
        // first /refresh fail with no trace why.
        var response = await IssueNewTokenAsync(user);
        if (response is null)
        {
            return StatusCode(StatusCodes.Status500InternalServerError,
                "Login failed, please try again.");
        }

        logger.LogInformation("Login OK for user {UserId} from {IP}", user.Id, ip);
        return Ok(response);
    }

    [HttpPost("refresh")]
    [EnableRateLimiting("AuthLimiter")]
    public async Task<ActionResult<LoginResponse>> Refresh([FromBody] RefreshRequest request)
    {
        var ip = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";

        var user = await userManager.FindByIdAsync(request.Id.ToString());

        if (user == null)
        {
            logger.LogWarning("Refresh FAILED: unknown user {UserId} from {IP}", request.Id, ip);
            return Unauthorized("Invalid refresh request");
        }

        if (user.RefreshTokenRevokedAt != null)
        {
            // Using a token that was already revoked at logout is suspicious.
            logger.LogWarning("Refresh FAILED: revoked token for user {UserId} from {IP}", user.Id, ip);
            return Unauthorized("Refresh token is revoked");
        }

        if (user.RefreshTokenExpiresAt <= DateTime.UtcNow)
        {
            logger.LogWarning("Refresh FAILED: expired token for user {UserId} from {IP}", user.Id, ip);
            return Unauthorized("Refresh token expired");
        }

        // Users who never logged in have no stored hash; BCrypt.Verify
        // throws on a null hash, so treat it as simply invalid.
        if (string.IsNullOrEmpty(user.RefreshTokenHash) ||
            !BCrypt.Net.BCrypt.Verify(request.RefreshToken, user.RefreshTokenHash))
        {
            logger.LogWarning("Refresh FAILED: invalid token for user {UserId} from {IP}", user.Id, ip);
            return Unauthorized("Invalid refresh token");
        }

        // Rotate the pair: IssueNewTokenAsync signs a fresh access token
        // AND persists the new refresh token hash + expiry, so the old
        // refresh token stops working after this call.
        var response = await IssueNewTokenAsync(user);
        if (response is null)
        {
            return StatusCode(StatusCodes.Status500InternalServerError,
                "Token refresh failed, please try again.");
        }

        logger.LogInformation("Refresh OK: token rotated for user {UserId} from {IP}", user.Id, ip);
        return Ok(response);
    }

    [HttpPost("logout")]
    [EnableRateLimiting("AuthLimiter")]
    public async Task<IActionResult> Logout([FromBody] LogoutRequest request)
    {
        var ip = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";

        var user = await userManager.FindByIdAsync(request.Id.ToString());

        // Do not reveal whether the user exists or the token is valid:
        // unknown user, wrong token and a successful logout all answer 200.
        if (user is null)
            return Ok();

        // A user who never logged in has no stored hash; BCrypt.Verify
        // throws on a null hash, so treat it as simply invalid.
        if (string.IsNullOrEmpty(user.RefreshTokenHash) ||
            !BCrypt.Net.BCrypt.Verify(request.RefreshToken, user.RefreshTokenHash))
            return Ok();

        user.RefreshTokenRevokedAt = DateTime.UtcNow;

        var updateResult = await userManager.UpdateAsync(user);
        if (!updateResult.Succeeded)
        {
            var errors = string.Join("; ",
                updateResult.Errors.Select(error => $"{error.Code}: {error.Description}"));

            logger.LogError("Logout persist FAILED for user {UserId}: {Errors}",
                user.Id, errors);
            return StatusCode(StatusCodes.Status500InternalServerError,
                "Logout failed, please try again.");
        }

        // A logout from an unusual IP is itself a security signal (stolen
        // token being killed), so the IP belongs here too.
        logger.LogInformation("Logout for user {UserId} from {IP}: refresh token revoked",
            user.Id, ip);

        return Ok();
    }

    private async Task<LoginResponse?> IssueNewTokenAsync(AppUser user)
    {

        // Roles live in Identity now (not on the entity as in v1).
       var roles = await userManager.GetRolesAsync(user);

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(ClaimTypes.Email, user.Email!)
        };

        claims.AddRange(
            roles.Select(role => new Claim(ClaimTypes.Role, role)));

        var key = new SymmetricSecurityKey(
            Encoding.UTF8.GetBytes(_jwt.Key));

        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var token = new JwtSecurityToken(
            issuer: _jwt.Issuer,
            audience: _jwt.Audience,
            claims: claims,
            expires: DateTime.UtcNow.AddMinutes(_jwt.AccessTokenExpireMinutes),
            signingCredentials: creds);

        var accessToken = new JwtSecurityTokenHandler().WriteToken(token);
        var refreshToken = GenerateRefreshToken();

        // Store refresh token securely (hash + expiry + not revoked).
        user.RefreshTokenHash = BCrypt.Net.BCrypt.HashPassword(refreshToken);
        user.RefreshTokenExpiresAt = DateTime.UtcNow.AddDays(_jwt.RefreshTokenExpireDays);
        user.RefreshTokenRevokedAt = null;

        var updateResult = await userManager.UpdateAsync(user);
        if (!updateResult.Succeeded)
        {
            // Same spirit as EnsureSucceeded() in the seeder, but on a
            // request path we abort issuance instead of crashing: log the
            // Identity error codes (never the token itself) and bail out.
            var errors = string.Join("; ",
                updateResult.Errors.Select(error => $"{error.Code}: {error.Description}"));

            logger.LogError("Token persist FAILED for user {UserId}: {Errors}",
                user.Id, errors);
            return null;
        }

        return new LoginResponse
        (
            AccessToken: accessToken,
            RefreshToken: refreshToken,
            UserId: user.Id
        );
    }

}