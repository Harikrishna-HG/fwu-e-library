using Microsoft.AspNetCore.Identity;
using Document.Repository.Data;
using Document.Repository.Services;
using Document.Repository.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Document.Repository.Mappers;
using Document.Repository.Models.Entities;
using Microsoft.AspNetCore.Authorization;

namespace Document.Repository.Controllers;

public class UserController : Controller
{
    private readonly ApplicationDbContext _context;
    private readonly UserManager<ApplicationUser> _userManager;

    private readonly ICollegeScopeProvider _scopeProvider;

    public UserController(UserManager<ApplicationUser> userManager, ApplicationDbContext context, ICollegeScopeProvider scopeProvider)
    {
        _scopeProvider = scopeProvider;
        _userManager = userManager;
        _context = context;
    }



    [Authorize(Roles = "Student,SuperAdmin,Admin,CollegeAdmin")]
    public async Task<IActionResult> Index()
    {
        var currentDate = DateTime.Now;
        var startOfMonth = new DateTime(currentDate.Year, currentDate.Month, 1);
        var startOfYear = new DateTime(currentDate.Year, 1, 1);

        // Staff see figures for the colleges they manage; students see library-wide totals.
        var projects = _context.Projects.AsNoTracking();
        if (User.IsStaff())
        {
            var scope = await _scopeProvider.GetAsync(User);
            projects = scope.Filter(projects);
            ViewBag.NoCollegeAssigned = scope.IsUnassigned;
        }

        var totalSubmitted = await projects.CountAsync(p => p.Status == ProjectStatus.Submitted);
        var totalApproved = await projects.CountAsync(p => p.Status == ProjectStatus.Approved);
        var totalRejected = await projects.CountAsync(p => p.Status == ProjectStatus.Rejected);

        var totalMonthlyUploads = await projects
            .CountAsync(p => p.CreatedDate >= startOfMonth);

        var totalAnnualUploads = await projects
            .CountAsync(p => p.CreatedDate >= startOfYear);

        var totalProjects = totalSubmitted + totalApproved + totalRejected;
        var checkedPercentage = totalProjects > 0 ? (totalApproved * 100 / totalProjects) : 0;


        // Fetch the latest notices
        var latestNotices = await _context.Notice
            .OrderByDescending(n => n.Date)
            .Take(5) // Fetch the latest 5 notices
            .ToListAsync();

        ViewBag.ProjectStats = new
        {
            Submitted = totalSubmitted,
            Approved = totalApproved,
            Rejected = totalRejected,
            MonthlyUploads = totalMonthlyUploads,
            AnnualUploads = totalAnnualUploads,
            CheckedPercentage = checkedPercentage
        };

        ViewBag.LatestNotices = latestNotices;
        return View();
    }

    [Authorize(Roles = "Student,SuperAdmin,Admin,CollegeAdmin")]

    public async Task<IActionResult> Profile()
    {
        //HttpContext.User

        var user = await _userManager.GetUserAsync(User);
        if (user == null)
        {
            return NotFound("User not found.");
        }

        var student = await _context.Students
            .Include(s => s.Programme)
                .ThenInclude(p => p.Department)
                    .ThenInclude(d => d.College)
            .Include(s => s.Projects)
            .Include(s => s.User)
            .FirstOrDefaultAsync(s => s.UserId == user.Id);

        if (student == null)
        {
            if (User.IsInRole("Student"))
            {
                return RedirectToAction("Create", "Students");
            }

            return NotFound("Student not found.");
        }

        var model = student.ToProfileViewModel();
        return View(model);
    }

    //Get Settings
    [Authorize(Roles = "Student,SuperAdmin,Admin,CollegeAdmin")]

    public IActionResult Settings()
    {
        return View();
    }
}