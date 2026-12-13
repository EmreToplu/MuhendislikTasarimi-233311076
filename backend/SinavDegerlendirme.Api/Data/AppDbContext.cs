using Microsoft.EntityFrameworkCore;
using SinavDegerlendirme.Api.Domain;

namespace SinavDegerlendirme.Api.Data;

public class AppDbContext : DbContext
{
    /// <summary>[RAPOR] Taslağa dönüş denetim kaydındaki kullanıcı bilgisi için (istek dışında null).</summary>
    internal IHttpContextAccessor? Http { get; }

    public AppDbContext(DbContextOptions<AppDbContext> options, IHttpContextAccessor? http = null) : base(options) => Http = http;

    // [RAPOR] Gönderilmiş rapor, sınav verisi değişince tek merkezde Taslak'a döner (ReportDraftGuard).
    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        await ReportDraftGuard.ApplyAsync(this, cancellationToken);
        return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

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
    public DbSet<DepartmentCatalogCourse> DepartmentCatalogCourses => Set<DepartmentCatalogCourse>();
    public DbSet<DepartmentCatalogOutcome> DepartmentCatalogOutcomes => Set<DepartmentCatalogOutcome>();
    public DbSet<DepartmentProgramOutcome> DepartmentProgramOutcomes => Set<DepartmentProgramOutcome>();
    public DbSet<AcademicTerm> AcademicTerms => Set<AcademicTerm>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    // [SINAV]
    public DbSet<GradeChange> GradeChanges => Set<GradeChange>();
    public DbSet<CourseEvaluationPlan> CourseEvaluationPlans => Set<CourseEvaluationPlan>();
    public DbSet<RuleVersion> RuleVersions => Set<RuleVersion>();
    public DbSet<TermResultSnapshot> TermResultSnapshots => Set<TermResultSnapshot>();
    // [YZ]
    public DbSet<AiRequestLog> AiRequestLogs => Set<AiRequestLog>();
    public DbSet<AiApiKey> AiApiKeys => Set<AiApiKey>();
    public DbSet<AiModelSetting> AiModelSettings => Set<AiModelSetting>();
    public DbSet<ImprovementSuggestion> ImprovementSuggestions => Set<ImprovementSuggestion>();
    // [RAPOR] soru bankası, sürekli iyileştirme, program çıktısı
    public DbSet<ImprovementAction> ImprovementActions => Set<ImprovementAction>();
    public DbSet<ProgramOutcome> ProgramOutcomes => Set<ProgramOutcome>();
    public DbSet<OutcomeProgramMap> OutcomeProgramMaps => Set<OutcomeProgramMap>();

    // [YONETIM]
    public DbSet<SystemAdmin> SystemAdmins => Set<SystemAdmin>();
    public DbSet<ErrorLog> ErrorLogs => Set<ErrorLog>();
    public DbSet<SecurityEvent> SecurityEvents => Set<SecurityEvent>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<SystemAdmin>(e => { e.HasIndex(x => x.Username).IsUnique(); e.Property(x => x.Username).HasMaxLength(100); });
        b.Entity<ErrorLog>(e => { e.HasIndex(x => x.ErrorNo); e.HasIndex(x => x.At); });
        b.Entity<SecurityEvent>(e => e.HasIndex(x => x.At));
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
            // Vize/Final/Bütünleme bir derste tek (Sequence = 0); Proje/Ödev/Uygulama/Kısa sınav için Sequence 1, 2, 3… [SINAV]
            e.HasIndex(x => new { x.CourseId, x.Type, x.Sequence }).IsUnique();
            e.HasMany(x => x.AnswerKeys).WithOne().HasForeignKey(x => x.ExamId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.OpticalRecords).WithOne().HasForeignKey(x => x.ExamId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Results).WithOne().HasForeignKey(x => x.ExamId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.QuestionOutcomes).WithOne().HasForeignKey(x => x.ExamId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Projects).WithOne().HasForeignKey(x => x.ExamId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<AiModelSetting>(e => e.HasIndex(x => x.Model).IsUnique());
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
        b.Entity<DepartmentCatalogCourse>(e =>
        {
            e.HasOne<Department>().WithMany().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.DepartmentId, x.Code }).IsUnique();
            e.HasMany(x => x.Outcomes).WithOne().HasForeignKey(o => o.CatalogCourseId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<AcademicTerm>(e => e.HasIndex(x => new { x.Year, x.Semester, x.DepartmentId }).IsUnique());
        b.Entity<AuditLog>(e =>
        {
            e.HasIndex(x => x.At);
            e.HasIndex(x => x.DepartmentId);
            e.HasIndex(x => x.CourseId);
            e.HasIndex(x => x.UserId);
        });
        // [SINAV]
        b.Entity<GradeChange>(e => e.HasIndex(x => new { x.ExamId, x.StudentNo }));
        b.Entity<CourseEvaluationPlan>(e => e.HasIndex(x => x.CourseId).IsUnique());
        b.Entity<RuleVersion>(e => e.HasIndex(x => new { x.Kind, x.EffectiveYear }));
        b.Entity<TermResultSnapshot>(e => e.HasIndex(x => x.CourseId));
        // [YZ]
        b.Entity<ImprovementSuggestion>(e =>
        {
            e.HasIndex(x => x.ExamId);
            e.HasOne<Exam>().WithMany().HasForeignKey(x => x.ExamId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<AiRequestLog>(e => e.HasIndex(x => x.At));
        // [RAPOR]
        b.Entity<ImprovementAction>(e => { e.HasIndex(x => x.CourseCode); e.HasIndex(x => x.CourseId); });
        b.Entity<OutcomeProgramMap>(e =>
        {
            e.HasKey(x => new { x.LearningOutcomeId, x.ProgramOutcomeId });
            e.HasOne<LearningOutcome>().WithMany().HasForeignKey(x => x.LearningOutcomeId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<ProgramOutcome>().WithMany().HasForeignKey(x => x.ProgramOutcomeId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}
