using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using StudentBackend.Entities;

namespace StudentBackend.Infrastructure;

public static class DataSeeder
{
    public static async Task SeedAsync(IServiceProvider services)
    {
        var userManager = services
            .GetRequiredService<UserManager<AppUser>>();

        var roleManager = services
            .GetRequiredService<RoleManager<AppRole>>();

        var db = services
            .GetRequiredService<StudentsDbContext>();

        // Seed only into an empty database.
        if (await userManager.Users.AnyAsync())
        {
            return;
        }

        await using var transaction =
            await db.Database.BeginTransactionAsync();

        await SeedRoleAsync(roleManager, "Admin");
        await SeedRoleAsync(roleManager, "Student");

        // Admins have no Student profile.
        await CreateUserAsync(
            userManager,
            email: "A@g.com",
            password: "Admin123!",
            role: "Admin");

        await CreateUserAsync(
            userManager,
            email: "alia.maher@admin.com",
            password: "Alia123!",
            role: "Admin");

        // Student accounts also receive Student profiles.
        await SeedStudentAsync(
            userManager,
            db,
            email: "S@g.com",
            password: "Student123!",
            name: "Student Student",
            age: 19,
            grade: 44);

        await SeedStudentAsync(
            userManager,
            db,
            email: "ali.ahmed@student.com",
            password: "Password1!",
            name: "Ali Ahmed",
            age: 20,
            grade: 88);

        await SeedStudentAsync(
            userManager,
            db,
            email: "fadi.khail@student.com",
            password: "Password2!",
            name: "Fadi Khail",
            age: 22,
            grade: 77);

        // UserManager saves users itself.
        // This SaveChanges persists the Student profiles.
        await db.SaveChangesAsync();

        await transaction.CommitAsync();
    }

    private static async Task SeedRoleAsync(RoleManager<AppRole> roleManager, string roleName)
    {
        if (await roleManager.RoleExistsAsync(roleName))
        {
            return;
        }

        var role = new AppRole
        {
            Id = Guid.NewGuid(),
            Name = roleName
        };

        var result = await roleManager.CreateAsync(role);

        EnsureSucceeded(result, $"Create role '{roleName}'");
    }

    private static async Task<AppUser> CreateUserAsync(UserManager<AppUser> userManager, string email,
        string password, string role)
    {
        var user = new AppUser
        {
            UserName = email,
            Email = email,
            EmailConfirmed = true
        };

        var createResult =
            await userManager.CreateAsync(user, password);

        EnsureSucceeded(createResult, $"Create user '{email}'");

        var roleResult =
            await userManager.AddToRoleAsync(user, role);

        EnsureSucceeded(roleResult, $"Assign role '{role}' to '{email}'");

        return user;
    }

    private static async Task SeedStudentAsync(UserManager<AppUser> userManager, StudentsDbContext db,
        string email, string password, string name, int age, int grade)
    {
        var user = await CreateUserAsync(
            userManager,
            email,
            password,
            role: "Student");

        db.Students.Add(new Student
        {
            // Shared PK: the profile copies the Identity user's ID.
            StudentId = user.Id,
            Name = name,
            Age = age,
            Grade = grade
        });
    }

    private static void EnsureSucceeded(IdentityResult result, string operation)
    {
        if (result.Succeeded)
        {
            return;
        }

        var errors = string.Join(
            "; ",
            result.Errors.Select(error =>
                $"{error.Code}: {error.Description}"));

        throw new InvalidOperationException(
            $"Seeding operation '{operation}' failed: {errors}");
    }
}