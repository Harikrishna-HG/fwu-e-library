using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using Document.Repository.Data;
using Document.Repository.Models.Entities;
using Document.Repository.Services;
using Microsoft.AspNetCore.Authorization;

namespace Document.Repository.Controllers
{
    public class NoticesController : Controller
    {
        private readonly ApplicationDbContext _context;

        private readonly IFileService _fileService;

        public NoticesController(ApplicationDbContext context, IFileService fileService)
        {
            _context = context;
            _fileService = fileService;
        }

        // GET: Notices

        [Authorize(Roles = "SuperAdmin")]
        public async Task<IActionResult> Index()
        {
            return View(await _context.Notice.ToListAsync());
        }

        // GET: Notices/Details/5
        [Authorize(Roles = "SuperAdmin")]
        public async Task<IActionResult> Details(int? id)
        {
            if (id == null)
            {
                return NotFound();
            }

            var notice = await _context.Notice
                .FirstOrDefaultAsync(m => m.Id == id);
            if (notice == null)
            {
                return NotFound();
            }

            return View(notice);
        }

        // GET: Notices/Create
        [Authorize(Roles = "SuperAdmin")]
        public IActionResult Create()
        {
            return View();
        }

        // POST: Notices/Create
        // To protect from overposting attacks, enable the specific properties you want to bind to.
        // For more details, see http://go.microsoft.com/fwlink/?LinkId=317598.
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "SuperAdmin")]
        public async Task<IActionResult> Create([Bind("Id,Title,File,Description,Date")] Notice notice)
        {
            if (notice.File == null)
            {
                ModelState.AddModelError("File", "Please choose a file to upload.");
            }

            if (ModelState.IsValid)
            {
                string[] allowedExtensions = { ".pdf", ".jpg", ".jpeg", ".png" };
                if (notice.File != null)
                {
                    try
                    {
                        notice.FilePath = await _fileService.SaveFileAsync(notice.File, "notice", allowedExtensions);
                    }
                    catch (ArgumentException ex)
                    {
                        ModelState.AddModelError("File", ex.Message);
                        return View(notice);
                    }
                    _context.Add(notice);
                    await _context.SaveChangesAsync();
                    return RedirectToAction("Index");
                }

            }
            return View(notice);
        }

        // GET: Notices/Edit/5
        [Authorize(Roles = "SuperAdmin")]
        public async Task<IActionResult> Edit(int? id)
        {
            if (id == null)
            {
                return NotFound();
            }

            var notice = await _context.Notice.FindAsync(id);
            if (notice == null)
            {
                return NotFound();
            }
            return View(notice);
        }

        // POST: Notices/Edit/5
        // To protect from overposting attacks, enable the specific properties you want to bind to.
        // For more details, see http://go.microsoft.com/fwlink/?LinkId=317598.

        [Authorize(Roles = "SuperAdmin")]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(int id, [Bind("Id,Title,FilePath,File,Description,Date")] Notice notice)
        {
            if (id != notice.Id)
            {
                return NotFound();
            }

            if (ModelState.IsValid)
            {
                var existingNotice = await _context.Notice.FindAsync(id);
                if (existingNotice == null)
                {
                    return NotFound();
                }

                existingNotice.Title = notice.Title;
                existingNotice.Description = notice.Description;
                existingNotice.Date = notice.Date;

                string? replacedFile = null;
                if (notice.File != null)
                {
                    try
                    {
                        var newFile = await _fileService.SaveFileAsync(notice.File, "notice", [".pdf", ".jpg", ".jpeg", ".png"]);
                        replacedFile = existingNotice.FilePath;
                        existingNotice.FilePath = newFile;
                    }
                    catch (ArgumentException ex)
                    {
                        ModelState.AddModelError("File", ex.Message);
                        return View(notice);
                    }
                }

                await _context.SaveChangesAsync();
                _fileService.TryDeleteFiles(replacedFile);
                return RedirectToAction(nameof(Index));
            }
            return View(notice);
        }

        // POST: Notices/Delete/5
        [Authorize(Roles = "SuperAdmin")]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(int id)
        {
            var notice = await _context.Notice.FindAsync(id);
            if (notice != null)
            {
                _context.Notice.Remove(notice);
                await _context.SaveChangesAsync();
                _fileService.TryDeleteFiles(notice.FilePath);
            }

            return RedirectToAction(nameof(Index));
        }

    }
}
