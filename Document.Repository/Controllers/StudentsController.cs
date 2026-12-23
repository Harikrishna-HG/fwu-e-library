using System.Text;
using System.Text.Encodings.Web;
using Document.Repository.Data;
using Document.Repository.Models;
using Document.Repository.Models.Entities;
using Document.Repository.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.UI.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace Document.Repository.Controllers
{
    public class StudentsController : Controller
    {
        private const string StaffRoles = "Admin,CollegeAdmin,SuperAdmin";
        private static readonly string[] ImageExtensions = [".jpg", ".jpeg", ".png"];

        private readonly ApplicationDbContext _context;
        private readonly IFileService _fileService;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly ICollegeScopeProvider _scopeProvider;
        private readonly IEmailSender _emailSender;

        public StudentsController(
            ApplicationDbContext context,
            IFileService fileService,
            UserManager<ApplicationUser> userManager,
            ICollegeScopeProvider scopeProvider,
            IEmailSender emailSender)
        {
            _context = context;
            _fileService = fileService;
            _userManager = userManager;
            _scopeProvider = scopeProvider;
            _emailSender = emailSender;
        }

        // GET: Students
        [Authorize(Roles = StaffRoles)]
        public async Task<IActionResult> Index(string searchString, string sortOrder)
        {
            ViewData["CurrentFilter"] = searchString;
            ViewData["NameSortParam"] = string.IsNullOrEmpty(sortOrder) ? "name_desc" : "";
            ViewData["RegSortParam"] = sortOrder == "reg" ? "reg_desc" : "reg";
            ViewData["CurrentSort"] = sortOrder;

            var scope = await _scopeProvider.GetAsync(User);
            var students = scope.Filter(_context.Students)
                .Include(s => s.Programme)
                    .ThenInclude(d => d.Department)
                        .ThenInclude(c => c.College)
                .AsNoTracking();

            if (!string.IsNullOrEmpty(searchString))
            {
                students = students.Where(s =>
                    s.Name.Contains(searchString) ||
                    s.RegistrationNumber.Contains(searchString));
            }

            students = sortOrder switch
            {
                "name_desc" => students.OrderByDescending(s => s.Name),
                "reg" => students.OrderBy(s => s.RegistrationNumber),
                "reg_desc" => students.OrderByDescending(s => s.RegistrationNumber),
                _ => students.OrderBy(s => s.Name),
            };

            return View(await students.ToListAsync());
        }

        // GET: Students/Details/5
        [Authorize(Roles = StaffRoles)]
        public async Task<IActionResult> Details(int? id)
        {
            var student = await FindAsync(id);
            return student == null ? NotFound() : View(student);
        }

        // Departments of a college, for the dependent dropdown. Public names, needed by
        // students choosing their own programme, so not limited to a staff member's college.
        [HttpGet]
        public async Task<IActionResult> GetDepartmentsByCollege(Guid collegeId)
        {
            var departments = await _context.Departments
                                            .Where(d => d.CollegeId == collegeId)
                                            .Select(d => new { d.Id, d.Name })
                                            .ToListAsync();

            return Json(departments);
        }

        [HttpGet]
        public async Task<IActionResult> GetProgrammeByDepartment(int departmentId)
        {
            var programmes = await _context.Programmes
                                            .Where(d => d.DepartmentId == departmentId)
                                            .Select(d => new { d.Id, d.Name })
                                            .ToListAsync();

            return Json(programmes);
        }

        // GET: Students/Create
        [Authorize(Roles = "Student")]
        public async Task<IActionResult> Create()
        {
            await PopulateListsAsync();
            return View();
        }

        // POST: Students/Create
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Student")]
        public async Task<IActionResult> Create([Bind("Name,RegistrationNumber,Semester,ProgrammeId,ProfilePicFile")] Student student)
        {
            var userId = _userManager.GetUserId(User);
            if (await _context.Students.AnyAsync(s => s.UserId == userId))
            {
                TempData["ErrorMessage"] = "Your account already has a student profile.";
                await PopulateListsAsync(student.ProgrammeId);
                return View(student);
            }

            await ValidateProgrammeAsync(student.ProgrammeId);

            if (ModelState.IsValid && await TrySaveProfilePicAsync(student.ProfilePicFile) is { Ok: true } picture)
            {
                student.ProfilePic = picture.Path;
                student.UserId = userId;
                _context.Add(student);
                await SaveOrDiscardAsync(picture.Path);

                TempData["SuccessMessage"] = "Student has been successfully added!";
                return RedirectToAction(nameof(Create));
            }

            await PopulateListsAsync(student.ProgrammeId);
            TempData["ErrorMessage"] = "Failed to add the student. Please check the form and try again.";
            return View(student);
        }

        // GET: Students/CreateForUser
        // Admin flow: creates a student login account AND its profile in one step.
        // Deliberately separate from Create above, which is student self-registration and
        // always assigns the profile to whoever is currently signed in.
        [Authorize(Roles = StaffRoles)]
        public async Task<IActionResult> CreateForUser()
        {
            await PopulateListsAsync();
            return View();
        }

        // POST: Students/CreateForUser
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = StaffRoles)]
        public async Task<IActionResult> CreateForUser(CreateStudentAccountViewModel model)
        {
            // Validate everything before creating anything. Creating the account first and
            // discovering a problem afterwards would strand a half-registered login.
            await ValidateProgrammeAsync(model.ProgrammeId);

            if (!string.IsNullOrWhiteSpace(model.Email))
            {
                var existingUser = await _userManager.FindByEmailAsync(model.Email.Trim());

                if (existingUser != null)
                {
                    var hasProfile = await _context.Students.AnyAsync(s => s.UserId == existingUser.Id);
                    ModelState.AddModelError(nameof(model.Email), hasProfile
                        ? "That email already has a student profile."
                        : "An account with that email already exists.");
                }
            }

            if (!ModelState.IsValid)
            {
                return await RedisplayCreateForUserAsync(model);
            }

            var user = new ApplicationUser { UserName = model.Email.Trim(), Email = model.Email.Trim() };
            var createResult = await _userManager.CreateAsync(user, model.Password);

            if (!createResult.Succeeded)
            {
                AddErrors(createResult);
                return await RedisplayCreateForUserAsync(model);
            }

            // The new account must be able to sign in and reach its own profile.
            var roleResult = await _userManager.AddToRoleAsync(user, "Student");
            if (!roleResult.Succeeded)
            {
                AddErrors(roleResult);
                await _userManager.DeleteAsync(user);
                return await RedisplayCreateForUserAsync(model);
            }

            var picture = await TrySaveProfilePicAsync(model.ProfilePicFile);
            if (!picture.Ok)
            {
                await _userManager.DeleteAsync(user);
                return await RedisplayCreateForUserAsync(model);
            }

            var newStudent = new Student
            {
                Name = model.Name,
                RegistrationNumber = model.RegistrationNumber,
                Semester = model.Semester,
                ProgrammeId = model.ProgrammeId,
                ProfilePic = picture.Path,
                UserId = user.Id
            };

            _context.Students.Add(newStudent);

            try
            {
                await SaveOrDiscardAsync(picture.Path);
            }
            catch
            {
                // Do not leave the account behind if the profile could not be stored. The
                // unsaved profile must be dropped first or this save would retry it.
                _context.Entry(newStudent).State = EntityState.Detached;
                await _userManager.DeleteAsync(user);
                throw;
            }

            await SendConfirmationAsync(user);

            TempData["FlashSuccess"] = _userManager.Options.SignIn.RequireConfirmedEmail
                ? $"Account '{user.Email}' created. The student must confirm it from the email we sent before signing in."
                : $"Student account '{user.Email}' has been created successfully!";
            return RedirectToAction(nameof(Index));
        }

        // GET: Students/Edit/5
        [Authorize(Roles = "Student," + StaffRoles)]
        [HttpGet]
        public async Task<IActionResult> Edit(int? id)
        {
            var student = await FindAsync(id);
            if (student == null)
            {
                return NotFound();
            }

            await PopulateListsAsync(student.ProgrammeId, student.Programme);
            return View(student);
        }

        // POST: Students/Edit/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Student," + StaffRoles)]
        public async Task<IActionResult> Edit(int id, [Bind("Id,Name,RegistrationNumber,Semester,ProgrammeId,ProfilePicFile")] Student student)
        {
            if (id != student.Id)
            {
                return NotFound();
            }

            var existing = await FindAsync(id);
            if (existing == null)
            {
                return NotFound();
            }

            await ValidateProgrammeAsync(student.ProgrammeId);

            if (ModelState.IsValid && await TrySaveProfilePicAsync(student.ProfilePicFile) is { Ok: true } picture)
            {
                existing.Name = student.Name;
                existing.RegistrationNumber = student.RegistrationNumber;
                existing.Semester = student.Semester;
                existing.ProgrammeId = student.ProgrammeId;

                string? replaced = null;
                if (picture.Path != null)
                {
                    replaced = existing.ProfilePic;
                    existing.ProfilePic = picture.Path;
                }

                await SaveOrDiscardAsync(picture.Path);
                _fileService.TryDeleteFiles(replaced);

                return User.IsStaff() ? RedirectToAction(nameof(Index)) : RedirectToAction("Profile", "User");
            }

            student.ProfilePic = existing.ProfilePic;
            student.Programme = existing.Programme;
            await PopulateListsAsync(student.ProgrammeId, existing.Programme);
            return View(student);
        }

        // POST: Students/Delete/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = StaffRoles)]
        public async Task<IActionResult> Delete(int id)
        {
            var student = await FindAsync(id);
            if (student == null)
            {
                return NotFound();
            }

            if (await _context.Projects.AnyAsync(p => p.StudentId == id))
            {
                TempData["FlashError"] = $"'{student.Name}' still has projects. Delete them first.";
                return RedirectToAction(nameof(Index));
            }

            _context.Students.Remove(student);
            await _context.SaveChangesAsync();
            _fileService.TryDeleteFiles(student.ProfilePic);

            return RedirectToAction(nameof(Index));
        }

        /// <summary>Staff: students of the colleges they manage. Students: themselves.</summary>
        private async Task<Student?> FindAsync(int? id)
        {
            IQueryable<Student> students;
            if (User.IsStaff())
            {
                students = (await _scopeProvider.GetAsync(User)).Filter(_context.Students);
            }
            else
            {
                var userId = _userManager.GetUserId(User);
                students = _context.Students.Where(s => s.UserId == userId);
            }

            return await students
                .Include(s => s.Programme)
                .ThenInclude(p => p.Department)
                .ThenInclude(d => d.College)
                .FirstOrDefaultAsync(s => s.Id == id);
        }

        /// <summary>
        /// What the user may place a student in: a student can choose any college, staff only
        /// the ones they manage.
        /// </summary>
        private async Task<CollegeScope> SelectionScopeAsync() =>
            User.IsStaff() ? await _scopeProvider.GetAsync(User) : new CollegeScope(true, null);

        private async Task ValidateProgrammeAsync(int programmeId)
        {
            var scope = await SelectionScopeAsync();
            if (!await scope.Filter(_context.Programmes).AnyAsync(p => p.Id == programmeId))
            {
                ModelState.AddModelError("ProgrammeId", "Please select a valid Program.");
            }
        }

        private async Task PopulateListsAsync(int? programmeId = null, Programme? current = null)
        {
            var scope = await SelectionScopeAsync();
            var programmes = await scope.Filter(_context.Programmes).AsNoTracking().ToListAsync();

            ViewData["ProgrammeId"] = new SelectList(programmes, "Id", "Name", programmeId);
            ViewData["CollegeId"] = new SelectList(
                await scope.Filter(_context.Colleges).AsNoTracking().ToListAsync(), "Id", "Name");

            if (current != null)
            {
                var collegeId = current.Department!.CollegeId;
                ViewData["SiblingDepartments"] = new SelectList(
                    await _context.Departments.AsNoTracking().Where(d => d.CollegeId == collegeId).ToListAsync(),
                    "Id", "Name", current.DepartmentId);
                ViewData["SiblingProgrammes"] = new SelectList(
                    programmes.Where(p => p.DepartmentId == current.DepartmentId), "Id", "Name", programmeId);
            }
        }

        private async Task<(bool Ok, string? Path)> TrySaveProfilePicAsync(IFormFile? file)
        {
            if (file == null)
            {
                return (true, null);
            }

            try
            {
                return (true, await _fileService.SaveFileAsync(file, "images/user", ImageExtensions));
            }
            catch (ArgumentException ex)
            {
                ModelState.AddModelError("ProfilePicFile", ex.Message);
                return (false, null);
            }
        }

        private async Task SaveOrDiscardAsync(string? newFile)
        {
            try
            {
                await _context.SaveChangesAsync();
            }
            catch
            {
                _fileService.TryDeleteFiles(newFile);
                throw;
            }
        }

        private async Task SendConfirmationAsync(ApplicationUser user)
        {
            var token = await _userManager.GenerateEmailConfirmationTokenAsync(user);
            var code = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));
            var callbackUrl = Url.Page(
                "/Account/ConfirmEmail",
                pageHandler: null,
                values: new { area = "Identity", userId = user.Id, code },
                protocol: Request.Scheme)!;

            await _emailSender.SendEmailAsync(user.Email!, "Confirm your email",
                "An FWU Central E-Library account has been created for you. " +
                $"Please confirm it by <a href='{HtmlEncoder.Default.Encode(callbackUrl)}'>clicking here</a>.");
        }

        private void AddErrors(IdentityResult result)
        {
            foreach (var error in result.Errors)
            {
                ModelState.AddModelError(string.Empty, error.Description);
            }
        }

        private async Task<IActionResult> RedisplayCreateForUserAsync(CreateStudentAccountViewModel model)
        {
            await PopulateListsAsync(model.ProgrammeId);
            TempData["ErrorMessage"] = "Failed to add the student. Please check the form and try again.";
            return View(nameof(CreateForUser), model);
        }
    }
}
