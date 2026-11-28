using EduTrack.Data;
using EduTrack.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EduTrack.Controllers
{
    [Authorize(Roles = "Admin")]
    public class InstructorController : Controller
    {
        private const long MaxImageBytes = 5 * 1024 * 1024;
        private static readonly string[] AllowedImageExtensions = { ".jpg", ".jpeg", ".png", ".gif", ".webp" };

        private readonly UserManager<ApplicationUser> _userManager;
        private readonly ApplicationDbContext _context;
        private readonly IWebHostEnvironment _webHostEnvironment;
        private readonly IConfiguration _configuration;

        public InstructorController(
            UserManager<ApplicationUser> userManager,
            ApplicationDbContext context,
            IWebHostEnvironment webHostEnvironment,
            IConfiguration configuration)
        {
            _userManager = userManager;
            _context = context;
            _webHostEnvironment = webHostEnvironment;
            _configuration = configuration;
        }

        [HttpGet]
        public async Task<IActionResult> Index()
        {
            var instructors = await _context.Instructors
                .AsNoTracking()
                .Include(i => i.User)
                .Include(i => i.Courses)
                .ToListAsync();

            return View(instructors);
        }

        [HttpGet]
        public IActionResult Create() => View();

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(Instructor instructor, IFormFile? ImageFile)
        {
            if (!ModelState.IsValid)
                return View(instructor);

            var email = instructor.Email.Trim();
            if (await _userManager.FindByEmailAsync(email) != null)
            {
                ModelState.AddModelError(nameof(instructor.Email), "هذا البريد الإلكتروني مستخدم بالفعل.");
                return View(instructor);
            }

            if (ImageFile != null && ImageFile.Length > 0)
            {
                var extension = Path.GetExtension(ImageFile.FileName).ToLowerInvariant();
                if (!AllowedImageExtensions.Contains(extension))
                    ModelState.AddModelError("ImageFile", "صيغة الصورة غير مدعومة. استخدم JPG أو PNG أو GIF أو WEBP.");
                else if (ImageFile.Length > MaxImageBytes)
                    ModelState.AddModelError("ImageFile", "حجم الصورة يجب ألا يتجاوز 5 ميجابايت.");

                if (!ModelState.IsValid)
                    return View(instructor);
            }

            var user = new ApplicationUser
            {
                UserName = email,
                Email = email,
                FullName = instructor.FullName.Trim(),
                Address = string.Empty,
                EmailConfirmed = true
            };

            var createResult = await _userManager.CreateAsync(user, _configuration["Seed:InstructorPassword"] ?? "Password1234");
            if (!createResult.Succeeded)
            {
                AddIdentityErrors(createResult);
                return View(instructor);
            }

            var roleResult = await _userManager.AddToRoleAsync(user, "Instructor");
            if (!roleResult.Succeeded)
            {
                AddIdentityErrors(roleResult);
                await _userManager.DeleteAsync(user);
                return View(instructor);
            }

            var savedFileName = await SaveImageAsync(ImageFile);

            _context.Instructors.Add(new Instructor
            {
                FullName = user.FullName,
                Email = email,
                Specialization = instructor.Specialization,
                Bio = instructor.Bio,
                UserId = user.Id,
                ImagePath = savedFileName
            });

            await _context.SaveChangesAsync();
            TempData["SuccessMessage"] = "تمت إضافة المحاضر بنجاح.";
            return RedirectToAction(nameof(Index));
        }

        [HttpGet]
        public async Task<IActionResult> Details(int id)
        {
            var instructor = await _context.Instructors
                .AsNoTracking()
                .Include(i => i.Courses)
                .FirstOrDefaultAsync(i => i.Id == id);

            if (instructor == null)
                return NotFound();

            return View(instructor);
        }

        private async Task<string?> SaveImageAsync(IFormFile? file)
        {
            if (file == null || file.Length == 0)
                return null;

            var folder = Path.Combine(_webHostEnvironment.WebRootPath, "images", "instructors");
            Directory.CreateDirectory(folder);

            var fileName = Guid.NewGuid().ToString() + Path.GetExtension(file.FileName).ToLowerInvariant();
            var filePath = Path.Combine(folder, fileName);

            await using var stream = new FileStream(filePath, FileMode.Create);
            await file.CopyToAsync(stream);

            return fileName;
        }

        private void AddIdentityErrors(IdentityResult result)
        {
            foreach (var error in result.Errors)
                ModelState.AddModelError(string.Empty, error.Description);
        }
    }
}
