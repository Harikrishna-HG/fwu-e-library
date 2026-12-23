using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Document.Repository.Data;
using Document.Repository.Models.Entities;
using Document.Repository.Services;
using Microsoft.AspNetCore.Authorization;

namespace Document.Repository.Controllers
{
    public class SliderImagesController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly IFileService _fileService;

        public SliderImagesController(ApplicationDbContext context, IFileService fileService)
        {
            _context = context;
            _fileService = fileService;
        }

        // GET: SliderImages
        [Authorize(Roles = "Admin,SuperAdmin")]
        public async Task<IActionResult> Index()
        {
            return View(await _context.SliderImage.ToListAsync());
        }

        // GET: SliderImages/Details/5
        [Authorize(Roles = "Admin,SuperAdmin")]
        public async Task<IActionResult> Details(int? id)
        {
            if (id == null)
            {
                return NotFound();
            }

            var sliderImage = await _context.SliderImage
                .FirstOrDefaultAsync(m => m.Id == id);
            if (sliderImage == null)
            {
                return NotFound();
            }

            return View(sliderImage);
        }

        // GET: SliderImages/Create
        [Authorize(Roles = "Admin,SuperAdmin")]
        public IActionResult Create()
        {
            return View();
        }

        // POST: SliderImages/Create
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Admin,SuperAdmin")]
        public async Task<IActionResult> Create([Bind("Id,Title,Description,ImageFile")] SliderImage sliderImage)
        {
            if (sliderImage.ImageFile == null)
            {
                ModelState.AddModelError("ImageFile", "Please choose a file to upload.");
            }

            if (ModelState.IsValid)
            {
                string[] allowedExtensions = { ".jpg", ".jpeg", ".png" };
                if (sliderImage.ImageFile != null)
                {
                    try
                    {
                        sliderImage.ImageUpload = await _fileService.SaveFileAsync(sliderImage.ImageFile, "SliderImages", allowedExtensions);
                    }
                    catch (ArgumentException ex)
                    {
                        ModelState.AddModelError("ImageFile", ex.Message);
                        return View(sliderImage);
                    }
                }

                _context.Add(sliderImage);
                await _context.SaveChangesAsync();
                return RedirectToAction(nameof(Index));
            }
            return View(sliderImage);
        }

        // GET: SliderImages/Edit/5
        [Authorize(Roles = "Admin,SuperAdmin")]
        public async Task<IActionResult> Edit(int? id)
        {
            if (id == null)
            {
                return NotFound();
            }

            var sliderImage = await _context.SliderImage.FindAsync(id);
            if (sliderImage == null)
            {
                return NotFound();
            }
            return View(sliderImage);
        }

        // POST: SliderImages/Edit/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Admin,SuperAdmin")]
        public async Task<IActionResult> Edit(int id, [Bind("Id,Title,Description,ImageUpload,ImageFile")] SliderImage sliderImage)
        {
            if (id != sliderImage.Id)
            {
                return NotFound();
            }

            if (ModelState.IsValid)
            {
                var existingSliderImage = await _context.SliderImage.FindAsync(id);
                if (existingSliderImage == null)
                {
                    return NotFound();
                }

                existingSliderImage.Title = sliderImage.Title;
                existingSliderImage.Description = sliderImage.Description;

                string? replacedFile = null;
                if (sliderImage.ImageFile != null)
                {
                    try
                    {
                        var newFile = await _fileService.SaveFileAsync(sliderImage.ImageFile, "SliderImages", [".jpg", ".jpeg", ".png"]);
                        replacedFile = existingSliderImage.ImageUpload;
                        existingSliderImage.ImageUpload = newFile;
                    }
                    catch (ArgumentException ex)
                    {
                        ModelState.AddModelError("ImageFile", ex.Message);
                        return View(sliderImage);
                    }
                }

                await _context.SaveChangesAsync();
                _fileService.TryDeleteFiles(replacedFile);
                return RedirectToAction(nameof(Index));
            }
            return View(sliderImage);
        }

        // POST: SliderImages/Delete/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Admin,SuperAdmin")]
        public async Task<IActionResult> Delete(int id)
        {
            var sliderImage = await _context.SliderImage.FindAsync(id);
            if (sliderImage != null)
            {
                _context.SliderImage.Remove(sliderImage);
                await _context.SaveChangesAsync();
                _fileService.TryDeleteFiles(sliderImage.ImageUpload);
            }

            return RedirectToAction(nameof(Index));
        }

    }
}
