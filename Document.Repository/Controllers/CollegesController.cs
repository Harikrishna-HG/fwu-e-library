using Document.Repository.Data;
using Document.Repository.Models.Entities;
using Document.Repository.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Document.Repository.Controllers
{
    // CollegeAdmins may view and edit their own college; only Admins add or remove colleges.
    [Authorize(Roles = "Admin,CollegeAdmin,SuperAdmin")]
    public class CollegesController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly ICollegeScopeProvider _scopeProvider;

        public CollegesController(ApplicationDbContext context, ICollegeScopeProvider scopeProvider)
        {
            _context = context;
            _scopeProvider = scopeProvider;
        }

        // GET: Colleges
        public async Task<IActionResult> Index()
        {
            var scope = await _scopeProvider.GetAsync(User);
            return View(await scope.Filter(_context.Colleges).ToListAsync());
        }

        // GET: Colleges/Details/5
        public async Task<IActionResult> Details(Guid? id)
        {
            var college = await FindAsync(id);
            return college == null ? NotFound() : View(college);
        }

        // GET: Colleges/Create
        [Authorize(Roles = "Admin,SuperAdmin")]
        public IActionResult Create()
        {
            return View();
        }

        // POST: Colleges/Create
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Admin,SuperAdmin")]
        public async Task<IActionResult> Create([Bind("Name,Contact,CampusChief,Address,Details")] College college)
        {
            if (!ModelState.IsValid)
            {
                TempData["ErrorMessage"] = "Failed to create the college. Please check the form and try again.";
                return View(college);
            }

            college.Id = Guid.NewGuid();
            _context.Add(college);
            await _context.SaveChangesAsync();

            TempData["SuccessMessage"] = "College created successfully!";
            return RedirectToAction(nameof(Create));
        }

        // GET: Colleges/Edit/5
        public async Task<IActionResult> Edit(Guid? id)
        {
            var college = await FindAsync(id);
            return college == null ? NotFound() : View(college);
        }

        // POST: Colleges/Edit/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(Guid id, [Bind("Id,Name,Contact,CampusChief,Address,Details")] College college)
        {
            if (id != college.Id)
            {
                return NotFound();
            }

            var existing = await FindAsync(id);
            if (existing == null)
            {
                return NotFound();
            }

            if (!ModelState.IsValid)
            {
                return View(college);
            }

            existing.Name = college.Name;
            existing.Contact = college.Contact;
            existing.CampusChief = college.CampusChief;
            existing.Address = college.Address;
            existing.Details = college.Details;
            await _context.SaveChangesAsync();
            return RedirectToAction(nameof(Index));
        }

        // POST: Colleges/Delete/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Admin,SuperAdmin")]
        public async Task<IActionResult> Delete(Guid id)
        {
            var college = await FindAsync(id);
            if (college == null)
            {
                return NotFound();
            }

            if (await _context.Departments.AnyAsync(d => d.CollegeId == id))
            {
                TempData["FlashError"] = $"'{college.Name}' still has departments. Delete or move them first.";
                return RedirectToAction(nameof(Index));
            }

            if (await _context.Users.AnyAsync(u => u.CollegeId == id))
            {
                TempData["FlashError"] = $"'{college.Name}' still has a CollegeAdmin assigned. Reassign them in Role Management first.";
                return RedirectToAction(nameof(Index));
            }

            _context.Colleges.Remove(college);
            await _context.SaveChangesAsync();
            return RedirectToAction(nameof(Index));
        }

        private async Task<College?> FindAsync(Guid? id)
        {
            var scope = await _scopeProvider.GetAsync(User);
            return await scope.Filter(_context.Colleges).FirstOrDefaultAsync(c => c.Id == id);
        }
    }
}
