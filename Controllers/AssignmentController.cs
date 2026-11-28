using EduTrack.Data;
using EduTrack.Models;
using EduTrack.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

[Authorize]
public class AssignmentsController : Controller
{
    private const long MaxAttachmentBytes = 10 * 1024 * 1024;

    private readonly ApplicationDbContext _context;
    private readonly IWebHostEnvironment _env;
    private readonly UserManager<ApplicationUser> _userManager;

    public AssignmentsController(
        ApplicationDbContext context,
        IWebHostEnvironment env,
        UserManager<ApplicationUser> userManager)
    {
        _context = context;
        _env = env;
        _userManager = userManager;
    }

    [HttpGet]
    [Authorize(Roles = "Instructor,Admin")]
    public async Task<IActionResult> Create(int courseId)
    {
        var course = await _context.Courses.AsNoTracking().FirstOrDefaultAsync(c => c.Id == courseId);
        if (course == null)
            return NotFound();

        if (!await CanManageCourseAsync(courseId))
            return Forbid();

        var model = new CreateAssignmentViewModel
        {
            CourseId = course.Id,
            CourseTitle = course.Title,
            Deadline = DateTime.Now.AddDays(7),
            MaxScore = 100
        };

        return View(model);
    }

    [HttpPost]
    [Authorize(Roles = "Instructor,Admin")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(CreateAssignmentViewModel model)
    {
        if (!ModelState.IsValid)
            return View(model);

        if (!await _context.Courses.AnyAsync(c => c.Id == model.CourseId))
        {
            ModelState.AddModelError(nameof(model.CourseId), "الكورس المحدد غير موجود.");
            return View(model);
        }

        if (!await CanManageCourseAsync(model.CourseId))
            return Forbid();

        string? uniqueFileName = null;
        var attachment = model.AttachmentFile;

        if (attachment != null && attachment.Length > 0)
        {
            var extension = Path.GetExtension(attachment.FileName).ToLowerInvariant();
            if (extension != ".pdf")
            {
                ModelState.AddModelError("AttachmentFile", "يجب أن يكون الملف بصيغة PDF");
                return View(model);
            }

            if (attachment.Length > MaxAttachmentBytes)
            {
                ModelState.AddModelError("AttachmentFile", "حجم الملف يجب ألا يتجاوز 10 ميجابايت.");
                return View(model);
            }

            var uploadsFolder = Path.Combine(_env.WebRootPath, "uploads", "assignments");
            Directory.CreateDirectory(uploadsFolder);

            uniqueFileName = Guid.NewGuid().ToString() + extension;
            var filePath = Path.Combine(uploadsFolder, uniqueFileName);

            await using var fileStream = new FileStream(filePath, FileMode.Create);
            await attachment.CopyToAsync(fileStream);
        }

        _context.Assignments.Add(new Assignment
        {
            Title = model.Title.Trim(),
            Description = model.Description ?? string.Empty,
            Deadline = model.Deadline,
            MaxDegree = model.MaxScore,
            CourseId = model.CourseId,
            AttachmentFilePath = uniqueFileName
        });

        await _context.SaveChangesAsync();
        return RedirectToAction("Details", "Courses", new { id = model.CourseId });
    }

    [HttpGet]
    [Authorize(Roles = "Instructor,Admin")]
    public async Task<IActionResult> Details(int id)
    {
        var assignment = await _context.Assignments
            .AsNoTracking()
            .Include(a => a.Course)
            .Include(a => a.Submissions)
                .ThenInclude(s => s.student)
            .FirstOrDefaultAsync(a => a.Id == id);

        if (assignment == null)
            return NotFound();

        if (!await CanManageCourseAsync(assignment.CourseId))
            return Forbid();

        return View(assignment);
    }

    private async Task<bool> CanManageCourseAsync(int courseId)
    {
        if (User.IsInRole("Admin"))
            return true;

        if (!User.IsInRole("Instructor"))
            return false;

        var instructor = await _context.Instructors.AsNoTracking()
            .FirstOrDefaultAsync(i => i.UserId == _userManager.GetUserId(User));

        return instructor != null &&
               await _context.Courses.AnyAsync(c => c.Id == courseId && c.InstructorId == instructor.Id);
    }
}
