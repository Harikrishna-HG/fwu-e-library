using Document.Repository.Data;
using Document.Repository.Models.Entities;
using Document.Repository.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Document.Repository.Controllers;

/// <summary>
/// Serves project PDFs. They are not static files because only approved projects are public.
/// </summary>
public class FilesController(
    ApplicationDbContext context,
    FileStorage storage,
    ICollegeScopeProvider scopeProvider,
    UserManager<ApplicationUser> userManager) : Controller
{
    [HttpGet("/uploads/{fileName}")]
    public async Task<IActionResult> ProjectDocument(string fileName)
    {
        var relativePath = "uploads/" + fileName;
        var projects = context.Projects
            .AsNoTracking()
            .Where(p => p.Documents!.Any(d => d.FilePath == relativePath));

        var isPublic = await projects.AnyAsync(p => p.Status == ProjectStatus.Approved);
        if (!isPublic && !await CanPreviewAsync(projects))
        {
            // Not Forbid: that would confirm the file exists.
            return NotFound();
        }

        string fullPath;
        try
        {
            fullPath = storage.Resolve(relativePath);
        }
        catch (ArgumentException)
        {
            return NotFound();
        }

        if (!System.IO.File.Exists(fullPath))
        {
            return NotFound();
        }

        // Revalidate every time, so a project that is later rejected stops being served.
        Response.Headers.CacheControl = isPublic ? "no-cache" : "private, no-store";
        return PhysicalFile(fullPath, "application/pdf", enableRangeProcessing: true);
    }

    private async Task<bool> CanPreviewAsync(IQueryable<Project> projects)
    {
        if (User.Identity?.IsAuthenticated != true)
        {
            return false;
        }

        var userId = userManager.GetUserId(User);
        if (await projects.AnyAsync(p => p.Student!.UserId == userId))
        {
            return true;
        }

        var scope = await scopeProvider.GetAsync(User);
        return await scope.Filter(projects).AnyAsync();
    }
}
