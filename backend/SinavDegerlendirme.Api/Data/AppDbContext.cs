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
    // [RAPOR] soru bankası, sürekli iyileştirme, program çıktısı
    public DbSet<ExamQuestionText> ExamQuestionTexts => Set<ExamQuestionText>();
    public DbSet<QuestionBankItem> QuestionBankItems => Set<QuestionBankItem>();
    public DbSet<QuestionBankUsage> QuestionBankUsages => Set<QuestionBankUsage>();
    public DbSet<ImprovementAction> ImprovementActions => Set<ImprovementAction>();
    public DbSet<ProgramOutcome> ProgramOutcomes => Set<ProgramOutcome>();
    public DbSet<OutcomeProgramMap> OutcomeProgramMaps => Set<OutcomeProgramMap>();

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

        // [RAPOR]
        b.Entity<ExamQuestionText>(e =>
        {
            e.HasKey(x => new { x.ExamId, x.Booklet, x.QuestionNo });
            e.HasOne<Exam>().WithMany().HasForeignKey(x => x.ExamId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<QuestionBankItem>(e =>
        {
            e.HasIndex(x => new { x.CourseCode, x.Fingerprint });
            e.HasMany(x => x.Usages).WithOne(u => u.Item).HasForeignKey(u => u.ItemId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<QuestionBankUsage>(e => e.HasIndex(x => new { x.ItemId, x.ExamId }).IsUnique());
        b.Entity<ImprovementAction>(e => e.HasIndex(x => x.CourseCode));
        b.Entity<OutcomeProgramMap>(e =>
        {
            e.HasKey(x => new { x.LearningOutcomeId, x.ProgramOutcomeId });
            e.HasOne<LearningOutcome>().WithMany().HasForeignKey(x => x.LearningOutcomeId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<ProgramOutcome>().WithMany().HasForeignKey(x => x.ProgramOutcomeId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}
