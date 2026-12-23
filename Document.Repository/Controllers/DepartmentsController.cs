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
    public class DepartmentsController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly ICollegeScopeProvider _scopeProvider;

        public DepartmentsController(ApplicationDbContext context, ICollegeScopeProvider scopeProvider)
        {
            _context = context;
            _scopeProvider = scopeProvider;
        }

        // GET: Departments
        public async Task<IActionResult> Index()
        {
            var scope = await _scopeProvider.GetAsync(User);
            return View(await scope.Filter(_context.Departments).Include(d => d.College).ToListAsync());
        }

        // GET: Departments/Details/5
        public async Task<IActionResult> Details(int? id)
        {
            var scope = await _scopeProvider.GetAsync(User);
            var department = await scope.Filter(_context.Departments)
                .Include(d => d.College)
                .FirstOrDefaultAsync(d => d.Id == id);

            return department == null ? NotFound() : View(department);
        }

        // GET: Departments/Create
        public async Task<IActionResult> Create()
        {
            await PopulateCollegesAsync();
            return View();
        }

        // POST: Departments/Create
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create([Bind("Name,Details,Head,Extension,CollegeId")] Department department)
        {
            await ValidateCollegeAsync(department.CollegeId);

            if (ModelState.IsValid)
            {
                _context.Add(department);
                await _context.SaveChangesAsync();
                return RedirectToAction(nameof(Index));
            }

            await PopulateCollegesAsync(department.CollegeId);
            return View(department);
        }

        // GET: Departments/Edit/5
        public async Task<IActionResult> Edit(int? id)
        {
            var scope = await _scopeProvider.GetAsync(User);
            var department = await scope.Filter(_context.Departments).FirstOrDefaultAsync(d => d.Id == id);
            if (department == null)
            {
                return NotFound();
            }

            await PopulateCollegesAsync(department.CollegeId);
            return View(department);
        }

        // POST: Departments/Edit/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(int id, [Bind("Id,Name,Details,Head,Extension,CollegeId")] Department department)
        {
            if (id != department.Id)
            {
                return NotFound();
            }

            var scope = await _scopeProvider.GetAsync(User);
            var existing = await scope.Filter(_context.Departments).FirstOrDefaultAsync(d => d.Id == id);
            if (existing == null)
            {
                return NotFound();
            }

            await ValidateCollegeAsync(department.CollegeId);

            if (ModelState.IsValid)
            {
                existing.Name = department.Name;
                existing.Details = department.Details;
                existing.Head = department.Head;
                existing.Extension = department.Extension;
                existing.CollegeId = department.CollegeId;
                await _context.SaveChangesAsync();
                return RedirectToAction(nameof(Index));
            }

            await PopulateCollegesAsync(department.CollegeId);
            return View(department);
        }

        // POST: Departments/Delete/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(int id)
        {
            var scope = await _scopeProvider.GetAsync(User);
            var department = await scope.Filter(_context.Departments).FirstOrDefaultAsync(d => d.Id == id);
            if (department == null)
            {
                return NotFound();
            }

            if (await _context.Programmes.AnyAsync(p => p.DepartmentId == id))
            {
                TempData["FlashError"] = $"'{department.Name}' still has programs. Delete or move them first.";
                return RedirectToAction(nameof(Index));
            }

            _context.Departments.Remove(department);
            await _context.SaveChangesAsync();
            return RedirectToAction(nameof(Index));
        }

        private async Task ValidateCollegeAsync(Guid collegeId)
        {
            var scope = await _scopeProvider.GetAsync(User);
            if (!await scope.Filter(_context.Colleges).AnyAsync(c => c.Id == collegeId))
            {
                ModelState.AddModelError("CollegeId", "Please select a valid college.");
            }
        }

        private async Task PopulateCollegesAsync(Guid? selectedId = null)
        {
            var scope = await _scopeProvider.GetAsync(User);
            ViewData["CollegeId"] = new SelectList(
                await scope.Filter(_context.Colleges).ToListAsync(), "Id", "Name", selectedId);
        }
    }
}
