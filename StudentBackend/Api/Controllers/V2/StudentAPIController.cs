using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using StudentBackend.Api.Models;
using StudentBackend.Entities;
using StudentBackend.Infrastructure;
using StudentBackend.Api.Support;
using StudentShared;
using StudentShared.Requests.V2;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore.Query.SqlExpressions;

namespace StudentBackend.Api.Controllers.V2;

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
        var students = await QueryStudents().ToListAsync();

        return Ok(students);
    }

    [Authorize(Roles = "Student")]
    [HttpGet("Passed", Name = "V2_GetPassedStudents")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<IEnumerable<StudentDto>>> GetPassedStudents()
    {
        var passed = await QueryStudents()
            .Where(s => s.Grade >= 50)
            .ToListAsync();

        return Ok(passed);
    }

    [AllowAnonymous]
    [HttpGet("AverageGrade", Name = "V2_GetAverageGrade")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<double>> GetAverageGrade()
    {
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
            logger.LogWarning("Access denied: user {Actor} tried to read student {StudentId}", Actor, id);
            return Forbid();
        }

        var student = await QueryStudents()
            .SingleOrDefaultAsync(s => s.Id == id);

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
    [ProducesResponseType(typeof(ConflictProblemDetails), StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<ActionResult<StudentDto>> AddStudent(CreateStudentRequestV2 request)
    {
        if (string.IsNullOrEmpty(request.Name) || request.Age < 0 || request.Grade < 0)
        {
            return BadRequest("Invalid student data.");
        }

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
            return MapCreateStudentIdentityFailure(createResult, request.Email);
        }

        var roleResult = await userManager.AddToRoleAsync(user, "Student");
        if (!roleResult.Succeeded)
        {
            logger.LogError("Student create FAILED: role assignment failed for {MaskedEmail}: {Errors}",
                EmailMasker.Mask(request.Email), roleResult.ToErrorSummary());
                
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
    public async Task<ActionResult<StudentDto>> UpdateStudent(Guid id, UpdateStudentRequestV2 request)
    {
        if (id == Guid.Empty || string.IsNullOrEmpty(request.Name) || request.Age < 0 || request.Grade < 0)
        {
            return BadRequest("Invalid student data.");
        }

        // Tracked query on purpose: this entity is modified and saved.
        var student = await db.Students.SingleOrDefaultAsync(s => s.StudentId == id);
        if (student is null)
        {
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
            .SingleAsync();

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
            return BadRequest($"Not accepted ID {id}");
        }

        var student = await db.Students.SingleOrDefaultAsync(s => s.StudentId == id);
        if (student is null)
        {
            return NotFound($"Student with ID {id} not found.");
        }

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
            logger.LogError("Student delete FAILED: identity refused to delete {StudentId}: {Errors}",
                id, deleteResult.ToErrorSummary());
            return StatusCode(StatusCodes.Status500InternalServerError,
                "The account could not be deleted, please try again.");
        }

        await transaction.CommitAsync();

        logger.LogInformation("Student deleted: {StudentId} {Name} by user {Actor}",
            id, student.Name, Actor);

        return NoContent();
    }

    private ActionResult<StudentDto> MapCreateStudentIdentityFailure(
        IdentityResult createResult,
        string email)
    {
        if (CheckPassword(createResult, email) is { } passwordFailure)
        {
            return passwordFailure;
        }

        if (CheckEmail(createResult, email) is { } emailFailure)
        {
            return emailFailure;
        }

        logger.LogError(
            "Student create FAILED: unexpected identity errors for {MaskedEmail}: {ErrorCodes}",
            EmailMasker.Mask(email),
            string.Join(", ", createResult.Errors.Select(e => e.Code)));

        return Problem(
            statusCode: StatusCodes.Status500InternalServerError,
            detail: "The account could not be created, please try again.");
    }

    private ActionResult<StudentDto>? CheckPassword(
        IdentityResult createResult,
        string email)
    {
        var passwordErrors = createResult.Errors
            .Where(error => error.Code
                is nameof(IdentityErrorDescriber.PasswordTooShort)
                or nameof(IdentityErrorDescriber.PasswordRequiresDigit)
                or nameof(IdentityErrorDescriber.PasswordRequiresLower)
                or nameof(IdentityErrorDescriber.PasswordRequiresUpper)
                or nameof(IdentityErrorDescriber.PasswordRequiresNonAlphanumeric)
                or nameof(IdentityErrorDescriber.PasswordRequiresUniqueChars))
            .ToList();

        if (passwordErrors.Count == 0)
        {
            return null;
        }

        foreach (var error in passwordErrors)
        {
            ModelState.AddModelError("Password", error.Description);
        }

        logger.LogWarning(
            "Student create REJECTED for {MaskedEmail}: {ErrorCodes}",
            EmailMasker.Mask(email),
            string.Join(", ", passwordErrors.Select(e => e.Code)));

        return ValidationProblem(ModelState);
    }

    private ActionResult<StudentDto>? CheckEmail(
        IdentityResult createResult,
        string email)
    {
        IdentityError? duplicate = null;
        IdentityError? emailError = null;

        outer: foreach (var error in createResult.Errors)
        {
            switch (error.Code)
            {
                case nameof(IdentityErrorDescriber.DuplicateEmail):
                case nameof(IdentityErrorDescriber.DuplicateUserName):
                    duplicate ??= error;
                    break outer;

                case nameof(IdentityErrorDescriber.InvalidEmail):
                case nameof(IdentityErrorDescriber.InvalidUserName):
                    emailError = error;
                    break outer;
            }
        }

        if (duplicate is not null)
        {
            logger.LogWarning(
                "Student create CONFLICT for {MaskedEmail}: {ErrorCode}",
                EmailMasker.Mask(email), duplicate.Code);

            const string duplicateMessage = "An account with this email already exists.";

            var conflictResult = Problem(
                statusCode: StatusCodes.Status409Conflict,
                detail: duplicateMessage);

            var conflictProblem = (ProblemDetails)conflictResult.Value!;
            conflictProblem.Extensions["errors"] = new Dictionary<string, string[]>
            {
                ["Email"] = [duplicateMessage]
            };

            return conflictResult;
        }

        if (emailError == null)
        {
            return null;
        }

        ModelState.AddModelError("Email", emailError.Description);

        logger.LogWarning(
            "Student create REJECTED for {MaskedEmail}: {ErrorCodes}",
            EmailMasker.Mask(email),
            emailError.Code);

        return ValidationProblem(ModelState);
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

    // EF-safe projection shared by the read endpoints: a direct
    // new-expression translates fully to SQL, unlike a method call,
    // which EF Core cannot translate inside a Join. The inner join is
    // intentional: every Student profile must have an Identity account.
    private IQueryable<StudentDto> QueryStudents()
    {
        return db.Students
            .AsNoTracking()
            .Join(
                db.Users.AsNoTracking(),
                s => s.StudentId,
                u => u.Id,
                (s, u) => new StudentDto
                {
                    Id = s.StudentId,
                    Name = s.Name,
                    Age = s.Age,
                    Grade = s.Grade,
                    Email = u.Email!,
                    Role = "Student"
                });
    }
}
