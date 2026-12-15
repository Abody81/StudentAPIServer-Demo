using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using StudentBackend.Entities;
using StudentBackend.Infrastructure;
using StudentShared;
using System.Security.Claims;

namespace StudentBackend.Api.Controllers.V2;

/// <summary>
/// V2 student management, backed by ASP.NET Core Identity + EF Core
/// (PostgreSQL) instead of the in-memory V1 <see cref="Student"/> list.
/// One person, one id: the Student profile's key IS the Identity user id.
/// </summary>
[ApiVersion("2.0")]
[ApiController]
[Authorize]
[EnableRateLimiting("ApiLimiter")]
[Route("api/v{version:apiVersion}/Students")]
public class StudentsController(
    StudentsDbContext db,
    IAuthorizationService authorizationService,
    ILogger<StudentsController> logger) : ControllerBase
{
    [Authorize(Roles = "Admin")]
    [EnableRateLimiting("HeavyLimiter")]
    [HttpGet("All", Name = "V2_GetAllStudents")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<IEnumerable<StudentDto>>> GetAllStudents()
    {
        // Admins have no Student profile, so only student accounts can
        // appear here. Emails live on the Identity user, hence the join.
        // An empty database returns 200 with an empty list, not 404.
        var students = await db.Students
            .AsNoTracking()
            .Join(db.Users.AsNoTracking(),
                s => s.StudentId,
                u => u.Id,
                (s, u) => ToDto(s, u.Email!))
            .ToListAsync();

        return Ok(students);
    }

    [Authorize(Roles = "Student")]
    [HttpGet("Passed", Name = "V2_GetPassedStudents")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<IEnumerable<StudentDto>>> GetPassedStudents()
    {
        // Same pass rule as V1 (Grade >= 50). An empty result returns
        // 200 with an empty list, not 404.
        var passed = await db.Students
            .AsNoTracking()
            .Where(s => s.Grade >= 50)
            .Join(db.Users.AsNoTracking(),
                s => s.StudentId,
                u => u.Id,
                (s, u) => ToDto(s, u.Email!))
            .ToListAsync();

        return Ok(passed);
    }

    [AllowAnonymous]
    [HttpGet("AverageGrade", Name = "V2_GetAverageGrade")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<double>> GetAverageGrade()
    {
        // AverageAsync over an empty table throws on the SQL side,
        // so existence is checked first.
        if (!await db.Students.AsNoTracking().AnyAsync())
        {
            return NotFound("No students found.");
        }

        var averageGrade = await db.Students
            .AsNoTracking()
            .AverageAsync(s => s.Grade);

        return Ok(averageGrade);
    }

    [HttpGet("{id}", Name = "V2_GetStudentById")]
    [Authorize(Roles = "Student,Admin")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<StudentDto>> GetStudentById(Guid id)
    {
        if (id == Guid.Empty)
        {
            return BadRequest($"Not accepted ID {id}");
        }

        AuthorizationResult authResult = await authorizationService.AuthorizeAsync(
            User,
            id,
            "StudentOwnerOrAdmin");

        if (!authResult.Succeeded)
        {
            // Authorization violation: a non-owner student trying to read
            // another user's record is a security signal worth an audit line.
            logger.LogWarning("Access denied: user {Actor} tried to read student {StudentId}", Actor, id);
            return Forbid();
        }

        var student = await db.Students
            .AsNoTracking()
            .Where(s => s.StudentId == id)
            .Join(db.Users.AsNoTracking(),
                s => s.StudentId,
                u => u.Id,
                (s, u) => ToDto(s, u.Email!))
            .FirstOrDefaultAsync();

        if (student is null)
        {
            return NotFound($"Student with ID {id} not found.");
        }

        return Ok(student);
    }

    // This controller manages Student accounts only: the role is constant,
    // which also avoids a GetRolesAsync call per student inside loops.
    private static StudentDto ToDto(Student s, string email) => new()
    {
        Id = s.StudentId,
        Name = s.Name,
        Age = s.Age,
        Grade = s.Grade,
        Email = email,
        Role = "Student"
    };

    // Actor identity for the audit trail, taken from the authenticated
    // user's claims - the same claims the rate limiter partitions by.
    private string Actor =>
        $"{User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "anonymous"} ({User.FindFirstValue(ClaimTypes.Role) ?? "no-role"})";
}
