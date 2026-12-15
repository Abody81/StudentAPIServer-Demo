using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using StudentBackend.Entities;
using StudentBackend.Infrastructure;
using StudentShared;
using StudentShared.Requests;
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
    UserManager<AppUser> userManager,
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

    [Authorize(Roles = "Admin")]
    [HttpPost(Name = "V2_AddStudent")]
    [ProducesResponseType(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<StudentDto>> AddStudent(CreateStudentRequest request)
    {
        // Same data rules as V1.
        if (string.IsNullOrEmpty(request.Name) || request.Age < 0 || request.Grade < 0)
        {
            logger.LogWarning("Student create REJECTED: invalid data by user {Actor}", Actor);
            return BadRequest("Invalid student data.");
        }

        // Admins have no Student profile, so creating one here would
        // corrupt the data shape. This endpoint is for Student accounts.
        if (!string.Equals(request.Role, "Student", StringComparison.OrdinalIgnoreCase))
        {
            logger.LogWarning("Student create REJECTED: non-student role '{Role}' by user {Actor}",
                request.Role, Actor);
            return BadRequest("Only the Student role can be created here.");
        }

        // Uniqueness through UserManager so Identity's own email
        // normalization decides what counts as "the same" address.
        if (await userManager.FindByEmailAsync(request.Email) is not null)
        {
            logger.LogWarning("Student create REJECTED: duplicate email {MaskedEmail} by user {Actor}",
                MaskEmail(request.Email), Actor);
            return Conflict($"An account with email '{request.Email}' already exists.");
        }

        // Two linked records (Identity account + Student profile) must be
        // created atomically: an account without a profile would break every
        // read endpoint above. Identity saves through the same scoped
        // DbContext, so its saves join this transaction too.
        await using var transaction = await db.Database.BeginTransactionAsync();

        var user = new AppUser
        {
            UserName = request.Email,
            Email = request.Email,
            EmailConfirmed = true
        };

        var createResult = await userManager.CreateAsync(user, request.Password);
        if (!createResult.Succeeded)
        {
            // Identity error codes only - the password itself must never
            // appear in the logs.
            var errors = string.Join("; ",
                createResult.Errors.Select(error => $"{error.Code}: {error.Description}"));

            logger.LogError("Student create FAILED: identity rejected account for {MaskedEmail}: {Errors}",
                MaskEmail(request.Email), errors);
            return BadRequest("The account could not be created. Check the request data.");
        }

        var roleResult = await userManager.AddToRoleAsync(user, "Student");
        if (!roleResult.Succeeded)
        {
            var errors = string.Join("; ",
                roleResult.Errors.Select(error => $"{error.Code}: {error.Description}"));

            logger.LogError("Student create FAILED: role assignment failed for {MaskedEmail}: {Errors}",
                MaskEmail(request.Email), errors);
            return StatusCode(StatusCodes.Status500InternalServerError,
                "The account could not be created, please try again.");
        }

        var student = new Student
        {
            StudentId = user.Id,
            Name = request.Name,
            Age = request.Age,
            Grade = request.Grade
        };

        db.Students.Add(student);
        await db.SaveChangesAsync();

        // Only now, with both records staged, does anything become permanent.
        await transaction.CommitAsync();

        logger.LogInformation("Student created: {StudentId} {Name} by user {Actor}",
            user.Id, request.Name, Actor);

        return CreatedAtRoute(
            "V2_GetStudentById",
            new { version = "2.0", id = user.Id },
            ToDto(student, user.Email!));
    }

    [Authorize(Roles = "Admin")]
    [HttpPut("{id}", Name = "V2_UpdateStudent")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<StudentDto>> UpdateStudent(Guid id, UpdateStudentRequest request)
    {
        if (id == Guid.Empty || string.IsNullOrEmpty(request.Name) || request.Age < 0 || request.Grade < 0)
        {
            logger.LogWarning("Student update REJECTED: invalid data (id {StudentId}) by user {Actor}", id, Actor);
            return BadRequest("Invalid student data.");
        }

        // Tracked query on purpose: this entity is modified and saved.
        var student = await db.Students.FirstOrDefaultAsync(s => s.StudentId == id);
        if (student is null)
        {
            // Updating a non-existent id can be probing.
            logger.LogWarning("Student update REJECTED: id {StudentId} not found - user {Actor}", id, Actor);
            return NotFound($"Student with ID {id} not found.");
        }

        // Only Name, Age and Grade change here. Email, password and role
        // belong to the Identity account and are never touched by updates.
        var (oldName, oldAge, oldGrade) = (student.Name, student.Age, student.Grade);

        student.Name = request.Name;
        student.Age = request.Age;
        student.Grade = request.Grade;

        await db.SaveChangesAsync();

        logger.LogInformation(
            "Student updated: {StudentId} by user {Actor} - name: {OldName} -> {NewName}, age: {OldAge} -> {NewAge}, grade: {OldGrade} -> {NewGrade}",
            id, Actor, oldName, student.Name, oldAge, student.Age, oldGrade, student.Grade);

        var email = await db.Users
            .AsNoTracking()
            .Where(u => u.Id == id)
            .Select(u => u.Email!)
            .FirstAsync();

        return Ok(ToDto(student, email));
    }

    [Authorize(Roles = "Admin")]
    [HttpDelete("{id}", Name = "V2_DeleteStudent")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteStudent(Guid id)
    {
        if (id == Guid.Empty)
        {
            logger.LogWarning("Student delete REJECTED: invalid id {StudentId} by user {Actor}", id, Actor);
            return BadRequest($"Not accepted ID {id}");
        }

        // Tracked on purpose: the profile is removed below.
        var student = await db.Students.FirstOrDefaultAsync(s => s.StudentId == id);
        if (student is null)
        {
            // Deleting a non-existent id can be probing. Admin accounts have
            // no Student profile, so this also refuses to delete admins here.
            logger.LogWarning("Student delete REJECTED: id {StudentId} not found - user {Actor}", id, Actor);
            return NotFound($"Student with ID {id} not found.");
        }

        // The account and its profile must disappear together: a profile
        // without its Identity account would break every read endpoint.
        await using var transaction = await db.Database.BeginTransactionAsync();

        var user = await userManager.FindByIdAsync(id.ToString());
        if (user is null)
        {
            // Impossible in practice (the profile's FK guarantees the
            // account), but a half-deleted state must never be committed.
            logger.LogError("Student delete FAILED: id {StudentId} has a profile but no Identity account", id);
            return StatusCode(StatusCodes.Status500InternalServerError,
                "The account could not be deleted, please try again.");
        }

        db.Students.Remove(student);
        await db.SaveChangesAsync();

        var deleteResult = await userManager.DeleteAsync(user);
        if (!deleteResult.Succeeded)
        {
            // Identity error codes only; nothing is committed.
            var errors = string.Join("; ",
                deleteResult.Errors.Select(error => $"{error.Code}: {error.Description}"));

            logger.LogError("Student delete FAILED: identity refused to delete {StudentId}: {Errors}",
                id, errors);
            return StatusCode(StatusCodes.Status500InternalServerError,
                "The account could not be deleted, please try again.");
        }

        // Both records staged: now the removal becomes permanent.
        await transaction.CommitAsync();

        logger.LogInformation("Student deleted: {StudentId} {Name} by user {Actor}",
            id, student.Name, Actor);

        return NoContent();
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

    // Same masking rule as the auth controller: emails stay recognizable
    // in the audit trail without spreading full PII through logs.
    private static string MaskEmail(string email)
    {
        var at = email.IndexOf('@');
        if (at <= 0) return "***";

        if (at <= 3)
            return string.Concat("***".AsSpan(), email.AsSpan(at));

        return string.Create(email.Length, (email, at), static (span, state) =>
        {
            var (src, atIdx) = state;
            src.AsSpan(0, 2).CopyTo(span);
            span.Slice(2, atIdx - 2).Fill('*');
            src.AsSpan(atIdx).CopyTo(span[atIdx..]);
        });
    }
}
