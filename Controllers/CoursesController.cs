using EduTrack.Data;
using EduTrack.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EduTrack.Controllers
{
    [Authorize]
    public class CoursesController : Controller
    {
        private const long MaxThumbnailBytes = 5 * 1024 * 1024;
        private static readonly string[] AllowedImageExtensions = { ".jpg", ".jpeg", ".png", ".gif", ".webp" };

        private readonly ApplicationDbContext _context;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly IWebHostEnvironment _webHostEnvironment;

        public CoursesController(
            ApplicationDbContext context,
            UserManager<ApplicationUser> userManager,
            IWebHostEnvironment webHostEnvironment)
        {
            _context = context;
            _userManager = userManager;
            _webHostEnvironment = webHostEnvironment;
        }

        public async Task<IActionResult> Index()
        {
            var query = _context.Courses.AsNoTracking().Include(c => c.Students);

            if (User.IsInRole("Admin"))
                return View(await query.ToListAsync());

            var userId = _userManager.GetUserId(User);

            if (User.IsInRole("Instructor"))
            {
                var instructor = await _context.Instructors.AsNoTracking()
                    .FirstOrDefaultAsync(i => i.UserId == userId);
                if (instructor != null)
                    return View(await query.Where(c => c.InstructorId == instructor.Id).ToListAsync());
            }
            else if (User.IsInRole("Student"))
            {
                return View(await query.Where(c => c.Students.Any(s => s.UserId == userId)).ToListAsync());
            }

            return View(new List<Course>());
        }

        [HttpGet]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> Create()
        {
            await LoadInstructorsAsync();
            return View();
        }

        [HttpPost]
        [Authorize(Roles = "Admin")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(Course course, IFormFile? ThumbnailFile)
        {
            await ValidateCourseAsync(course.InstructorId);
            ValidateThumbnail(ThumbnailFile);

            if (!ModelState.IsValid)
            {
                await LoadInstructorsAsync();
                return View(course);
            }

            course.ThumbnailPath = await SaveThumbnailAsync(ThumbnailFile);

            _context.Courses.Add(course);
            await _context.SaveChangesAsync();
            TempData["SuccessMessage"] = "تمت إضافة الكورس بنجاح.";
            return RedirectToAction(nameof(Index));
        }

        [HttpGet]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> Edit(int id)
        {
            var course = await _context.Courses.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id);
            if (course == null)
                return NotFound();

            await LoadInstructorsAsync();
            return View(course);
        }

        [HttpPost]
        [Authorize(Roles = "Admin")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(int id, Course course, IFormFile? ThumbnailFile)
        {
            if (id != course.Id)
                return NotFound();

            var existingCourse = await _context.Courses.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id);
            if (existingCourse == null)
                return NotFound();

            await ValidateCourseAsync(course.InstructorId);
            ValidateThumbnail(ThumbnailFile);

            if (!ModelState.IsValid)
            {
                await LoadInstructorsAsync();
                return View(course);
            }

            var newFileName = await SaveThumbnailAsync(ThumbnailFile);
            course.ThumbnailPath = newFileName ?? existingCourse.ThumbnailPath;

            _context.Courses.Update(course);
            await _context.SaveChangesAsync();

            // حذف الصورة القديمة فقط بعد نجاح الحفظ وبوجود صورة جديدة فعلية
            if (newFileName != null && !string.IsNullOrEmpty(existingCourse.ThumbnailPath))
                DeleteThumbnail(existingCourse.ThumbnailPath);

            TempData["SuccessMessage"] = "تم حفظ تعديلات الكورس.";
            return RedirectToAction(nameof(Index));
        }

        public async Task<IActionResult> Details(int id)
        {
            var course = await _context.Courses
                .AsNoTracking()
                .Include(c => c.Instructor)
                .Include(c => c.Students)
                .Include(c => c.Assignments)
                    .ThenInclude(a => a.Submissions)
                .FirstOrDefaultAsync(c => c.Id == id);

            if (course == null)
                return NotFound();

            if (User.IsInRole("Instructor"))
            {
                var instructor = await _context.Instructors.AsNoTracking()
                    .FirstOrDefaultAsync(i => i.UserId == _userManager.GetUserId(User));
                if (instructor == null || instructor.Id != course.InstructorId)
                    return Forbid();
            }

            return View(course);
        }

        private async Task LoadInstructorsAsync()
        {
            ViewBag.Instructors = await _context.Instructors.AsNoTracking()
                .OrderBy(i => i.FullName)
                .ToListAsync();
        }

        private async Task ValidateCourseAsync(int instructorId)
        {
            if (!await _context.Instructors.AnyAsync(i => i.Id == instructorId))
                ModelState.AddModelError("InstructorId", "المحاضر المحدد غير موجود.");
        }

        private void ValidateThumbnail(IFormFile? file)
        {
            if (file == null || file.Length == 0)
                return;

            var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
            if (!AllowedImageExtensions.Contains(extension))
                ModelState.AddModelError("ThumbnailFile", "صيغة الصورة غير مدعومة. استخدم JPG أو PNG أو GIF أو WEBP.");
            else if (file.Length > MaxThumbnailBytes)
                ModelState.AddModelError("ThumbnailFile", "حجم الصورة يجب ألا يتجاوز 5 ميجابايت.");
        }

        private async Task<string?> SaveThumbnailAsync(IFormFile? file)
        {
            if (file == null || file.Length == 0)
                return null;

            var folder = Path.Combine(_webHostEnvironment.WebRootPath, "images", "courses");
            Directory.CreateDirectory(folder);

            var fileName = Guid.NewGuid().ToString() + Path.GetExtension(file.FileName).ToLowerInvariant();
            var filePath = Path.Combine(folder, fileName);

            await using var stream = new FileStream(filePath, FileMode.Create);
            await file.CopyToAsync(stream);

            return fileName;
        }

        private void DeleteThumbnail(string fileName)
        {
            var path = Path.Combine(_webHostEnvironment.WebRootPath, "images", "courses", fileName);
            if (System.IO.File.Exists(path))
                System.IO.File.Delete(path);
        }
    }
}
