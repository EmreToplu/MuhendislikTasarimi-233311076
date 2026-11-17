using Microsoft.EntityFrameworkCore;
using SinavDegerlendirme.Api.Domain;

namespace SinavDegerlendirme.Api.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<User> Users => Set<User>();
    public DbSet<PasswordResetRequest> PasswordResetRequests => Set<PasswordResetRequest>();
    public DbSet<Course> Courses => Set<Course>();
    public DbSet<CourseInstructor> CourseInstructors => Set<CourseInstructor>();
    public DbSet<Exam> Exams => Set<Exam>();
    public DbSet<AnswerKey> AnswerKeys => Set<AnswerKey>();
    public DbSet<ExamProject> ExamProjects => Set<ExamProject>();
    public DbSet<OpticalRecord> OpticalRecords => Set<OpticalRecord>();
    public DbSet<ExamResult> ExamResults => Set<ExamResult>();
    public DbSet<LearningOutcome> LearningOutcomes => Set<LearningOutcome>();
    public DbSet<QuestionOutcome> QuestionOutcomes => Set<QuestionOutcome>();
    public DbSet<BolognaOutcome> BolognaOutcomes => Set<BolognaOutcome>();
    public DbSet<GradingScheme> GradingSchemes => Set<GradingScheme>();
    public DbSet<GradeRange> GradeRanges => Set<GradeRange>();
    public DbSet<SystemSettings> SystemSettings => Set<SystemSettings>();
    public DbSet<OpticalLayout> OpticalLayouts => Set<OpticalLayout>();
    // [ROLLER]
    public DbSet<Faculty> Faculties => Set<Faculty>();
    public DbSet<Department> Departments => Set<Department>();
    public DbSet<AcademicTerm> AcademicTerms => Set<AcademicTerm>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<User>(e =>
        {
            e.HasIndex(x => x.Email).IsUnique();
            e.Property(x => x.Email).HasMaxLength(200);
            e.Property(x => x.FullName).HasMaxLength(200);
            e.Property(x => x.StaffNo).HasMaxLength(50);
        });

        b.Entity<CourseInstructor>(e =>
        {
            e.HasKey(x => new { x.CourseId, x.UserId });
            e.HasOne(x => x.Course).WithMany(c => c.Instructors).HasForeignKey(x => x.CourseId);
            e.HasOne(x => x.User).WithMany(u => u.Courses).HasForeignKey(x => x.UserId);
        });

        b.Entity<Course>(e =>
        {
            e.Property(x => x.Code).HasMaxLength(30);
            e.Property(x => x.Name).HasMaxLength(200);
            e.HasIndex(x => new { x.Code, x.AcademicYear, x.Semester });
        });

        b.Entity<Exam>(e =>
        {
            // Bir derste her sınav türünden yalnızca bir tane bulunur.
            e.HasIndex(x => new { x.CourseId, x.Type }).IsUnique();
            e.HasMany(x => x.AnswerKeys).WithOne().HasForeignKey(x => x.ExamId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.OpticalRecords).WithOne().HasForeignKey(x => x.ExamId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Results).WithOne().HasForeignKey(x => x.ExamId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.QuestionOutcomes).WithOne().HasForeignKey(x => x.ExamId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Projects).WithOne().HasForeignKey(x => x.ExamId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<ExamResult>(e => e.HasIndex(x => new { x.ExamId, x.StudentNo }));

        b.Entity<QuestionOutcome>(e =>
        {
            e.HasKey(x => new { x.ExamId, x.Booklet, x.QuestionNo, x.LearningOutcomeId });
            e.HasOne(x => x.LearningOutcome).WithMany().HasForeignKey(x => x.LearningOutcomeId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<LearningOutcome>(e => e.HasIndex(x => x.CourseCode));
        b.Entity<BolognaOutcome>(e => e.HasIndex(x => x.CourseCode));

        b.Entity<GradingScheme>(e =>
            e.HasMany(x => x.Ranges).WithOne().HasForeignKey(x => x.GradingSchemeId).OnDelete(DeleteBehavior.Cascade));

        b.Entity<SystemSettings>(e => e.Property(x => x.Id).ValueGeneratedNever());

        // [ROLLER]
        b.Entity<Department>(e =>
        {
            e.HasOne(x => x.Faculty).WithMany(f => f.Departments).HasForeignKey(x => x.FacultyId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => x.FacultyId);
        });
        b.Entity<AcademicTerm>(e => e.HasIndex(x => new { x.Year, x.Semester }).IsUnique());
        b.Entity<AuditLog>(e =>
        {
            e.HasIndex(x => x.At);
            e.HasIndex(x => x.DepartmentId);
        });
    }
}
