using Document.Repository.Data;
using Document.Repository.Models.Entities;
using Document.Repository.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace Document.Repository.Controllers
{
    public class ProjectsController : Controller
    {
        private const string StaffRoles = "Admin,CollegeAdmin,SuperAdmin";
        private const string StaffAndStudentRoles = "Student,Admin,CollegeAdmin,SuperAdmin";

        private readonly ApplicationDbContext _context;
        private readonly IFileService _fileService;
        private readonly ICollegeScopeProvider _scopeProvider;
        private readonly UserManager<ApplicationUser> _userManager;

        public ProjectsController(
            ApplicationDbContext context,
            IFileService fileService,
            ICollegeScopeProvider scopeProvider,
            UserManager<ApplicationUser> userManager)
        {
            _context = context;
            _fileService = fileService;
            _scopeProvider = scopeProvider;
            _userManager = userManager;
        }

        [HttpPost]
        [Authorize(Roles = StaffRoles)]
        public async Task<IActionResult> ChangeStatus(int id, ProjectStatus status)
        {
            if (!Enum.IsDefined(status))
            {
                return BadRequest();
            }

            var project = await (await AccessibleProjectsAsync()).FirstOrDefaultAsync(p => p.Id == id);
            if (project == null)
            {
                return NotFound();
            }

            project.Status = status;
            await _context.SaveChangesAsync();

            return RedirectToAction(nameof(Index));
        }

        // GET: Projects
        [Authorize(Roles = StaffRoles)]
        public async Task<IActionResult> Index(string searchString, string sortOrder)
        {
            ViewData["CurrentFilter"] = searchString;
            ViewData["TitleSortParam"] = string.IsNullOrEmpty(sortOrder) ? "title_desc" : "";
            ViewData["DateSortParam"] = sortOrder == "Date" ? "date_desc" : "Date";
            ViewData["CurrentSort"] = sortOrder;

            var projectsQuery = (await AccessibleProjectsAsync())
                .Include(p => p.Student)
                .Include(p => p.Tags)
                .AsNoTracking();

            if (!string.IsNullOrEmpty(searchString))
            {
                projectsQuery = projectsQuery.Where(p =>
                    p.Title.Contains(searchString) ||
                    p.Abstract.Contains(searchString));
            }

            projectsQuery = sortOrder switch
            {
                "title_desc" => projectsQuery.OrderByDescending(p => p.Title),
                "Date" => projectsQuery.OrderBy(p => p.CreatedDate),
                "date_desc" => projectsQuery.OrderByDescending(p => p.CreatedDate),
                _ => projectsQuery.OrderBy(p => p.Title)
            };

            return View(await projectsQuery.ToListAsync());
        }

        // GET: Projects/Details/5
        [Authorize(Roles = StaffRoles)]
        public async Task<IActionResult> Details(int? id)
        {
            var project = await (await AccessibleProjectsAsync())
                .Include(p => p.Student)
                .Include(p => p.Documents)
                .Include(p => p.Tags)
                .FirstOrDefaultAsync(p => p.Id == id);

            return project == null ? NotFound() : View(project);
        }

        // GET: Projects/Create
        [Authorize(Roles = StaffAndStudentRoles)]
        public async Task<IActionResult> Create()
        {
            if (!User.IsStaff() && await CurrentStudentIdAsync() == null)
            {
                TempData["FlashError"] = "Complete your student profile before submitting a project.";
                return RedirectToAction("Create", "Students");
            }

            await PopulateCreateListsAsync();
            return View();
        }

        // POST: Projects/Create
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = StaffAndStudentRoles)]
        public async Task<IActionResult> Create([Bind("Title,Abstract,StudentId,ThumbnailFile")] Project project, List<IFormFile> Documents, List<int> Tags)
        {
            await ResolveStudentAsync(project);

            if (ModelState.IsValid)
            {
                var upload = await SaveUploadsAsync(project.ThumbnailFile, Documents);
                if (upload != null)
                {
                    project.CreatedDate = DateTime.Now;
                    project.Status = ProjectStatus.Submitted;
                    project.Thumbnail = upload.Thumbnail;
                    project.Documents = upload.Documents;
                    project.Tags = await _context.Tags.Where(t => Tags.Contains(t.Id)).ToListAsync();

                    _context.Add(project);
                    await SaveOrDiscardAsync(upload);

                    TempData["SuccessMessage"] = "Project has been successfully submitted!";
                    return RedirectToAction(nameof(Create));
                }
            }

            await PopulateCreateListsAsync(project.StudentId);
            TempData["ErrorMessage"] = "Failed to submit the project. Please check the form and try again.";
            return View(project);
        }

        // GET: Projects/Edit/5
        [Authorize(Roles = StaffAndStudentRoles)]
        public async Task<IActionResult> Edit(int? id)
        {
            var project = await FindForChangeAsync(id);
            if (project == null)
            {
                return NotFound();
            }

            if (IsLockedForStudent(project))
            {
                return LockedResult();
            }

            await PopulateEditListsAsync(project.StudentId);
            return View(project);
        }

        // POST: Projects/Edit/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = StaffAndStudentRoles)]
        public async Task<IActionResult> Edit(int id, [Bind("Id,Title,Abstract,StudentId,ThumbnailFile")] Project project, List<IFormFile> Documents, List<int> Tags)
        {
            if (id != project.Id)
            {
                return NotFound();
            }

            var existing = await FindForChangeAsync(id);
            if (existing == null)
            {
                return NotFound();
            }

            if (IsLockedForStudent(existing))
            {
                return LockedResult();
            }

            await ResolveStudentAsync(project);

            if (ModelState.IsValid)
            {
                var upload = await SaveUploadsAsync(project.ThumbnailFile, Documents);
                if (upload != null)
                {
                    var replacedFiles = new List<string?>();

                    existing.Title = project.Title;
                    existing.Abstract = project.Abstract;
                    existing.StudentId = project.StudentId;
                    existing.Tags = await _context.Tags.Where(t => Tags.Contains(t.Id)).ToListAsync();

                    if (upload.Thumbnail != null)
                    {
                        replacedFiles.Add(existing.Thumbnail);
                        existing.Thumbnail = upload.Thumbnail;
                    }

                    if (upload.Documents.Count > 0)
                    {
                        replacedFiles.AddRange(existing.Documents!.Select(d => d.FilePath));
                        _context.Documents.RemoveRange(existing.Documents!);
                        existing.Documents!.AddRange(upload.Documents);
                    }

                    // Changed content needs another look; a staff correction does not.
                    if (!User.IsStaff())
                    {
                        existing.Status = ProjectStatus.Submitted;
                    }

                    await SaveOrDiscardAsync(upload);
                    _fileService.TryDeleteFiles([.. replacedFiles]);

                    return RedirectToProjectList();
                }
            }

            // The form shows the current files and tags alongside what the user typed.
            project.Thumbnail = existing.Thumbnail;
            project.Documents = existing.Documents;
            project.Tags = existing.Tags;
            await PopulateEditListsAsync(project.StudentId);
            return View(project);
        }

        // POST: Projects/Delete/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = StaffAndStudentRoles)]
        public async Task<IActionResult> Delete(int id)
        {
            var project = await FindForChangeAsync(id);
            if (project == null)
            {
                return NotFound();
            }

            if (IsLockedForStudent(project))
            {
                return LockedResult();
            }

            string?[] files = [project.Thumbnail, .. project.Documents!.Select(d => d.FilePath)];

            _context.Projects.Remove(project);
            await _context.SaveChangesAsync();
            _fileService.TryDeleteFiles(files);

            return RedirectToProjectList();
        }

        /// <summary>Staff: projects of the colleges they manage. Students: their own.</summary>
        private async Task<IQueryable<Project>> AccessibleProjectsAsync()
        {
            if (User.IsStaff())
            {
                return (await _scopeProvider.GetAsync(User)).Filter(_context.Projects);
            }

            var userId = _userManager.GetUserId(User);
            return _context.Projects.Where(p => p.Student!.UserId == userId);
        }

        private async Task<Project?> FindForChangeAsync(int? id) =>
            await (await AccessibleProjectsAsync())
                .Include(p => p.Documents)
                .Include(p => p.Tags)
                .FirstOrDefaultAsync(p => p.Id == id);

        private bool IsLockedForStudent(Project project) =>
            !User.IsStaff() && project.Status is ProjectStatus.Approved or ProjectStatus.Published;

        private IActionResult LockedResult()
        {
            TempData["FlashError"] = "This project has been approved, so it can no longer be changed. Contact your college if it needs a correction.";
            return RedirectToAction("Profile", "User");
        }

        private IActionResult RedirectToProjectList() =>
            User.IsStaff() ? RedirectToAction(nameof(Index)) : RedirectToAction("Profile", "User");

        private async Task<int?> CurrentStudentIdAsync()
        {
            var userId = _userManager.GetUserId(User);
            return await _context.Students
                .Where(s => s.UserId == userId)
                .Select(s => (int?)s.Id)
                .FirstOrDefaultAsync();
        }

        private async Task<IQueryable<Student>> SelectableStudentsAsync() =>
            (await _scopeProvider.GetAsync(User)).Filter(_context.Students);

        /// <summary>
        /// A student always submits as themselves, whatever the form says. Staff must pick a
        /// student they manage.
        /// </summary>
        private async Task ResolveStudentAsync(Project project)
        {
            if (User.IsStaff())
            {
                if (!await (await SelectableStudentsAsync()).AnyAsync(s => s.Id == project.StudentId))
                {
                    ModelState.AddModelError("StudentId", "Please select a valid Student.");
                }
                return;
            }

            ModelState.Remove("StudentId");
            var studentId = await CurrentStudentIdAsync();
            if (studentId == null)
            {
                ModelState.AddModelError("StudentId", "Complete your student profile first.");
                return;
            }
            project.StudentId = studentId.Value;
        }

        private sealed record SavedUpload(string? Thumbnail, List<Models.Entities.Document> Documents)
        {
            public string?[] AllPaths => [Thumbnail, .. Documents.Select(d => d.FilePath)];
        }

        /// <summary>
        /// Stores every uploaded file, or none of them: returns null, with the reason in
        /// ModelState, if any file is rejected.
        /// </summary>
        private async Task<SavedUpload?> SaveUploadsAsync(IFormFile? thumbnailFile, List<IFormFile> documentFiles)
        {
            string? thumbnail = null;
            var documents = new List<Models.Entities.Document>();
            var field = "ThumbnailFile";

            try
            {
                if (thumbnailFile != null)
                {
                    thumbnail = await _fileService.SaveFileAsync(thumbnailFile, "uploads/thumbnails", [".jpg", ".jpeg", ".png"]);
                }

                field = "Documents";
                foreach (var file in documentFiles)
                {
                    documents.Add(new Models.Entities.Document
                    {
                        FileName = Path.GetFileName(file.FileName), // Original name, for display only
                        FileType = ".pdf",
                        FilePath = await _fileService.SaveFileAsync(file, "uploads", [".pdf"]),
                        ProjectId = 0 // Set by EF from the project's Documents collection
                    });
                }

                return new SavedUpload(thumbnail, documents);
            }
            catch (ArgumentException ex)
            {
                ModelState.AddModelError(field, $"File upload failed: {ex.Message}");
                _fileService.TryDeleteFiles(new SavedUpload(thumbnail, documents).AllPaths);
                return null;
            }
        }

        private async Task SaveOrDiscardAsync(SavedUpload upload)
        {
            try
            {
                await _context.SaveChangesAsync();
            }
            catch
            {
                _fileService.TryDeleteFiles(upload.AllPaths);
                throw;
            }
        }

        private async Task PopulateStudentsAsync(int? selectedId)
        {
            // Students never choose an author, so they are not sent the list of names either.
            if (User.IsStaff())
            {
                ViewData["StudentId"] = new SelectList(
                    await (await SelectableStudentsAsync()).OrderBy(s => s.Name).ToListAsync(), "Id", "Name", selectedId);
            }
        }

        private async Task PopulateCreateListsAsync(int? studentId = null)
        {
            await PopulateStudentsAsync(studentId);
            ViewBag.Tags = await _context.Tags.Select(t => new { t.Id, t.Name }).ToListAsync();
        }

        private async Task PopulateEditListsAsync(int studentId)
        {
            await PopulateStudentsAsync(studentId);
            ViewBag.Tags = new SelectList(await _context.Tags.ToListAsync(), "Id", "Name");
        }
    }
}
