using Document.Repository.Data;
using Document.Repository.Models.Entities;
using Document.Repository.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace Document.Repository.Controllers
{
    [Authorize(Roles = "Admin,CollegeAdmin,SuperAdmin")]
    public class ProgrammesController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly ICollegeScopeProvider _scopeProvider;

        public ProgrammesController(ApplicationDbContext context, ICollegeScopeProvider scopeProvider)
        {
            _context = context;
            _scopeProvider = scopeProvider;
        }

        // GET: Programmes
        public async Task<IActionResult> Index()
        {
            var scope = await _scopeProvider.GetAsync(User);
            return View(await scope.Filter(_context.Programmes)
                .Include(p => p.Department)
                .ThenInclude(d => d.College)
                .ToListAsync());
        }

        // GET: Programmes/Details/5
        public async Task<IActionResult> Details(int? id)
        {
            var programme = await FindAsync(id);
            return programme == null ? NotFound() : View(programme);
        }

        // Departments of a college, for the dependent dropdown
        [HttpGet]
        public async Task<IActionResult> GetDepartmentsByCollege(Guid collegeId)
        {
            var scope = await _scopeProvider.GetAsync(User);
            var departments = await scope.Filter(_context.Departments)
                .Where(d => d.CollegeId == collegeId)
                .Select(d => new { d.Id, d.Name })
                .ToListAsync();

            return Json(departments);
        }

        // GET: Programmes/Create
        public async Task<IActionResult> Create()
        {
            await PopulateListsAsync();
            return View();
        }

        // POST: Programmes/Create
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create([Bind("Name,Details,DepartmentId")] Programme programme)
        {
            await ValidateDepartmentAsync(programme.DepartmentId);

            if (ModelState.IsValid)
            {
                _context.Add(programme);
                await _context.SaveChangesAsync();
                return RedirectToAction(nameof(Index));
            }

            await PopulateListsAsync(programme.DepartmentId);
            return View(programme);
        }

        // GET: Programmes/Edit/5
        public async Task<IActionResult> Edit(int? id)
        {
            var programme = await FindAsync(id);
            if (programme == null)
            {
                return NotFound();
            }

            await PopulateListsAsync(programme.DepartmentId, programme.Department!.CollegeId);
            return View(programme);
        }

        // POST: Programmes/Edit/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(int id, [Bind("Id,Name,Details,DepartmentId")] Programme programme)
        {
            if (id != programme.Id)
            {
                return NotFound();
            }

            var existing = await FindAsync(id);
            if (existing == null)
            {
                return NotFound();
            }

            await ValidateDepartmentAsync(programme.DepartmentId);

            if (ModelState.IsValid)
            {
                existing.Name = programme.Name;
                existing.Details = programme.Details;
                existing.DepartmentId = programme.DepartmentId;
                await _context.SaveChangesAsync();
                return RedirectToAction(nameof(Index));
            }

            programme.Department = existing.Department;
            await PopulateListsAsync(programme.DepartmentId, existing.Department!.CollegeId);
            return View(programme);
        }

        // POST: Programmes/Delete/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(int id)
        {
            var programme = await FindAsync(id);
            if (programme == null)
            {
                return NotFound();
            }

            if (await _context.Students.AnyAsync(s => s.ProgrammeId == id))
            {
                TempData["FlashError"] = $"'{programme.Name}' still has students. Delete or move them first.";
                return RedirectToAction(nameof(Index));
            }

            _context.Programmes.Remove(programme);
            await _context.SaveChangesAsync();
            return RedirectToAction(nameof(Index));
        }

        private async Task<Programme?> FindAsync(int? id)
        {
            var scope = await _scopeProvider.GetAsync(User);
            return await scope.Filter(_context.Programmes)
                .Include(p => p.Department)
                .ThenInclude(d => d.College)
                .FirstOrDefaultAsync(p => p.Id == id);
        }

        private async Task ValidateDepartmentAsync(int departmentId)
        {
            var scope = await _scopeProvider.GetAsync(User);
            if (!await scope.Filter(_context.Departments).AnyAsync(d => d.Id == departmentId))
            {
                ModelState.AddModelError("DepartmentId", "Please select a valid Department.");
            }
        }

        private async Task PopulateListsAsync(int? departmentId = null, Guid? collegeId = null)
        {
            var scope = await _scopeProvider.GetAsync(User);
            var departments = await scope.Filter(_context.Departments).ToListAsync();

            ViewData["DepartmentId"] = new SelectList(departments, "Id", "Name", departmentId);
            ViewData["CollegeId"] = new SelectList(
                await scope.Filter(_context.Colleges).ToListAsync(), "Id", "Name", collegeId);
            ViewData["SiblingDepartments"] = new SelectList(
                departments.Where(d => d.CollegeId == collegeId), "Id", "Name", departmentId);
        }
    }
}
