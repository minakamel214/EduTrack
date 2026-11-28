using EduTrack.Data;
using EduTrack.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EduTrack.Controllers
{
    [Authorize]
    public class SubmissionsController : Controller
    {
        private const long MaxSolutionBytes = 50 * 1024 * 1024;
        private static readonly string[] AllowedExtensions = { ".zip", ".rar", ".pdf" };

        private readonly ApplicationDbContext _context;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly IWebHostEnvironment _env;

        public SubmissionsController(
            ApplicationDbContext context,
            UserManager<ApplicationUser> userManager,
            IWebHostEnvironment env)
        {
            _context = context;
            _userManager = userManager;
            _env = env;
        }

        [HttpGet]
        [Authorize(Roles = "Student")]
        public async Task<IActionResult> Submit(int assignmentId)
        {
            var assignment = await _context.Assignments.AsNoTracking()
                .FirstOrDefaultAsync(a => a.Id == assignmentId);
            if (assignment == null)
                return NotFound();

            ViewBag.AssignmentId = assignment.Id;
            ViewBag.AssignmentTitle = assignment.Title;

            if (DateTime.Now > assignment.Deadline)
                TempData["ErrorMessage"] = "انتهى موعد التسليم لهذا التاسك.";

            return View();
        }

        [HttpPost]
        [Authorize(Roles = "Student")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Submit(int assignmentId, IFormFile? solutionFile, string? studentNotes)
        {
            var assignment = await _context.Assignments.AsNoTracking()
                .FirstOrDefaultAsync(a => a.Id == assignmentId);
            if (assignment == null)
                return NotFound();

            ViewBag.AssignmentId = assignment.Id;
            ViewBag.AssignmentTitle = assignment.Title;

            if (DateTime.Now > assignment.Deadline)
            {
                TempData["ErrorMessage"] = "انتهى موعد التسليم لهذا التاسك.";
                return View();
            }

            if (solutionFile == null || solutionFile.Length == 0)
            {
                TempData["ErrorMessage"] = "الرجاء تحميل ملف الحل.";
                return View();
            }

            var extension = Path.GetExtension(solutionFile.FileName).ToLowerInvariant();
            if (!AllowedExtensions.Contains(extension))
            {
                TempData["ErrorMessage"] = "يجب أن يكون الملف بصيغة .zip أو .rar أو .pdf فقط.";
                return View();
            }

            if (solutionFile.Length > MaxSolutionBytes)
            {
                TempData["ErrorMessage"] = "حجم الملف يجب ألا يتجاوز 50 ميجابايت.";
                return View();
            }

            var student = await GetOrCreateCurrentStudentAsync();
            if (student == null)
            {
                TempData["ErrorMessage"] = "تعذر تحديد بيانات الطالب. سجل الدخول مرة أخرى.";
                return View();
            }

            if (student.CourseId != assignment.CourseId)
            {
                TempData["ErrorMessage"] = "يجب أن تكون مسجلاً في الكورس الخاص بهذا التاسك قبل التسليم.";
                return View();
            }

            if (await _context.Submissions.AnyAsync(s => s.AssignmentId == assignment.Id && s.StudentId == student.Id))
            {
                TempData["ErrorMessage"] = "لقد قمت بتسليم حل هذا التاسك بالفعل.";
                return View();
            }

            var uploadsFolder = Path.Combine(_env.WebRootPath, "uploads", "submissions");
            Directory.CreateDirectory(uploadsFolder);

            var uniqueFileName = Guid.NewGuid().ToString() + extension;
            var filePath = Path.Combine(uploadsFolder, uniqueFileName);

            await using (var fileStream = new FileStream(filePath, FileMode.Create))
            {
                await solutionFile.CopyToAsync(fileStream);
            }

            _context.Submissions.Add(new Submission
            {
                AssignmentId = assignment.Id,
                StudentId = student.Id,
                SolutionFilePath = uniqueFileName,
                StudentNotes = string.IsNullOrWhiteSpace(studentNotes) ? null : studentNotes.Trim(),
                Status = "Pending",
                SubmittedAt = DateTime.Now
            });

            await _context.SaveChangesAsync();
            TempData["SuccessMessage"] = "تم تسليم الحل بنجاح.";
            return RedirectToAction(nameof(MySubmissions));
        }

        [HttpGet]
        [Authorize(Roles = "Instructor,Admin")]
        public async Task<IActionResult> Grade(int Id)
        {
            var submission = await _context.Submissions
                .AsNoTracking()
                .Include(s => s.Assignment)
                    .ThenInclude(a => a!.Course)
                .Include(s => s.student)
                .FirstOrDefaultAsync(s => s.Id == Id);

            if (submission == null)
                return NotFound();

            if (!await CanManageCourseAsync(submission.Assignment?.CourseId ?? 0))
                return Forbid();

            return View(submission);
        }

        [HttpPost]
        [Authorize(Roles = "Instructor,Admin")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Grade(int Id, int grade, string? feedback)
        {
            var submission = await _context.Submissions
                .Include(s => s.Assignment)
                    .ThenInclude(a => a!.Course)
                .FirstOrDefaultAsync(s => s.Id == Id);

            if (submission == null)
                return NotFound();

            if (!await CanManageCourseAsync(submission.Assignment?.CourseId ?? 0))
                return Forbid();

            var maxDegree = submission.Assignment?.MaxDegree ?? 100;
            if (grade < 0 || grade > maxDegree)
            {
                TempData["ErrorMessage"] = $"الدرجة يجب أن تكون بين 0 و {maxDegree}.";
                return RedirectToAction(nameof(Grade), new { Id });
            }

            submission.Grade = grade;
            submission.InstructorFeedback = string.IsNullOrWhiteSpace(feedback) ? null : feedback.Trim();
            submission.Status = "Graded";

            await _context.SaveChangesAsync();
            TempData["SuccessMessage"] = "تم حفظ التقييم بنجاح.";
            return RedirectToAction(nameof(Grade), new { Id });
        }

        [HttpGet]
        [Authorize(Roles = "Student")]
        public async Task<IActionResult> MySubmissions()
        {
            var userId = _userManager.GetUserId(User);

            var submissions = await _context.Submissions
                .AsNoTracking()
                .Include(s => s.student)
                .Include(s => s.Assignment)
                    .ThenInclude(a => a!.Course)
                .Where(s => s.student!.UserId == userId)
                .OrderByDescending(s => s.SubmittedAt)
                .ToListAsync();

            return View(submissions);
        }

        private async Task<Student?> GetOrCreateCurrentStudentAsync()
        {
            var userId = _userManager.GetUserId(User);
            var student = await _context.Students.FirstOrDefaultAsync(s => s.UserId == userId);
            if (student != null)
                return student;

            // حساب طالب بدون سجل Student: أنشئ السجل تلقائياً بدلاً من NullReferenceException
            var user = await _userManager.GetUserAsync(User);
            if (user == null)
                return null;

            student = new Student
            {
                UserId = user.Id,
                FullName = user.FullName,
                PhoneNumber = user.PhoneNumber ?? string.Empty
            };

            _context.Students.Add(student);
            await _context.SaveChangesAsync();
            return student;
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
}
