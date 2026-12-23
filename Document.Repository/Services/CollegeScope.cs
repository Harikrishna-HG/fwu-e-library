using System.Security.Claims;
using Document.Repository.Data;
using Document.Repository.Models.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Document.Repository.Services;

/// <summary>
/// Which colleges a staff member may work with. Admin and SuperAdmin see everything; a
/// CollegeAdmin sees one college; anyone else, including a CollegeAdmin with no college
/// assigned, sees nothing.
/// </summary>
public sealed record CollegeScope(bool AllColleges, Guid? CollegeId)
{
    public bool IsUnassigned => !AllColleges && CollegeId == null;

    // Comparing against a null CollegeId matches no rows, which is what "unassigned" needs.
    public IQueryable<College> Filter(IQueryable<College> query) =>
        AllColleges ? query : query.Where(c => c.Id == CollegeId);

    public IQueryable<Department> Filter(IQueryable<Department> query) =>
        AllColleges ? query : query.Where(d => d.CollegeId == CollegeId);

    public IQueryable<Programme> Filter(IQueryable<Programme> query) =>
        AllColleges ? query : query.Where(p => p.Department!.CollegeId == CollegeId);

    public IQueryable<Student> Filter(IQueryable<Student> query) =>
        AllColleges ? query : query.Where(s => s.Programme!.Department!.CollegeId == CollegeId);

    public IQueryable<Project> Filter(IQueryable<Project> query) =>
        AllColleges ? query : query.Where(p => p.Student!.Programme!.Department!.CollegeId == CollegeId);
}

public interface ICollegeScopeProvider
{
    Task<CollegeScope> GetAsync(ClaimsPrincipal user);
}

public class CollegeScopeProvider(ApplicationDbContext context, UserManager<ApplicationUser> userManager)
    : ICollegeScopeProvider
{
    public async Task<CollegeScope> GetAsync(ClaimsPrincipal user)
    {
        if (user.IsInRole("Admin") || user.IsInRole("SuperAdmin"))
        {
            return new CollegeScope(true, null);
        }

        if (!user.IsInRole("CollegeAdmin"))
        {
            return new CollegeScope(false, null);
        }

        // Read from the database rather than a claim so a reassignment applies immediately.
        var userId = userManager.GetUserId(user);
        var collegeId = await context.Users
            .Where(u => u.Id == userId)
            .Select(u => u.CollegeId)
            .FirstOrDefaultAsync();

        return new CollegeScope(false, collegeId);
    }
}

public static class StaffExtensions
{
    public static bool IsStaff(this ClaimsPrincipal user) =>
        user.IsInRole("Admin") || user.IsInRole("SuperAdmin") || user.IsInRole("CollegeAdmin");
}
