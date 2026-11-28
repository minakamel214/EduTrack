using EduTrack.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

[Authorize(Roles = "Admin")]
public class StudentsController : Controller
{
    private readonly ApplicationDbContext _context;

    public StudentsController(ApplicationDbContext context)
    {
        _context = context;
    }

    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var students = await _context.Students
            .AsNoTracking()
            .Include(s => s.Course)
            .Include(s => s.Submissions)
            .OrderBy(s => s.FullName)
            .ToListAsync();

        return View(students);
    }

    [HttpGet]
    public async Task<IActionResult> AssignCourse(int id)
    {
        var student = await _context.Students.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id);
        if (student == null)
            return NotFound();

        await LoadCoursesAsync();
        return View(student);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AssignCourse(int id, int courseId)
    {
        var student = await _context.Students.FirstOrDefaultAsync(s => s.Id == id);
        if (student == null)
            return NotFound();

        if (!await _context.Courses.AnyAsync(c => c.Id == courseId))
        {
            ModelState.AddModelError(nameof(courseId), "الكورس المحدد غير موجود.");
            await LoadCoursesAsync();
            return View(student);
        }

        student.CourseId = courseId;
        await _context.SaveChangesAsync();
        TempData["SuccessMessage"] = "تم إسناد الطالب إلى الكورس.";
        return RedirectToAction(nameof(Index));
    }

    private async Task LoadCoursesAsync()
    {
        ViewBag.Courses = await _context.Courses.AsNoTracking()
            .OrderBy(c => c.Title)
            .ToListAsync();
    }
}
