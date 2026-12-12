using SinavDegerlendirme.Api.Domain;

namespace SinavDegerlendirme.Api.Logic;

public enum ImprovementAccess { None, ReadOnly, Write }

/// <summary>
/// [RAPOR] İyileştirme kaydının hangi derse ait sayıldığını belirleyen saf kural.
/// CourseId doluysa yalnızca o derse aittir. CourseId boş (eski) kayıtlarda ders kodu + yıl + dönem eşleşmeli VE kaydın yazıldığı bölüm
/// (denetim kaydından) dersin bölümüyle aynı olmalı; bölüm bilgisi yoksa kayıt yalnızca salt okunur görünür.
/// </summary>
public static class ImprovementAccessRules
{
    public static ImprovementAccess Decide(int? recordCourseId, string recordCode, string recordYear, Semester recordSemester, int? writtenDepartmentId,
        int courseId, string courseCode, string courseYear, Semester courseSemester, int? courseDepartmentId)
    {
        if (recordCourseId != null) return recordCourseId == courseId ? ImprovementAccess.Write : ImprovementAccess.None;
        if (!string.Equals(recordCode, courseCode, StringComparison.OrdinalIgnoreCase) || recordYear != courseYear || recordSemester != courseSemester)
            return ImprovementAccess.None;
        if (writtenDepartmentId == null) return ImprovementAccess.ReadOnly;
        return writtenDepartmentId == courseDepartmentId ? ImprovementAccess.Write : ImprovementAccess.None;
    }
}
