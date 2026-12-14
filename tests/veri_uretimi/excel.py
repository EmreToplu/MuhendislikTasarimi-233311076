"""Giriş bilgileri Excel'i: her fakülte bir sayfa; bölüm bölüm hocalar, giriş bilgileri ve ders sayıları; dekan ve başkanlar vurgulu."""
import sys
import os; sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from lib import sql
from openpyxl import Workbook
from openpyxl.styles import Alignment, Border, Font, PatternFill, Side
from openpyxl.utils import get_column_letter

OUT = sys.argv[1] if len(sys.argv) > 1 else os.path.dirname(os.path.abspath(__file__)) + "/Ogretim_Elemanlari_Giris_Bilgileri.xlsx"
ROLE = {0: "Dekan", 2: "Öğretim Elemanı", 3: "Bölüm Başkanı", 4: "Asistan"}
ORDER = {0: 0, 3: 1, 2: 2, 4: 3}
SIFRE = os.environ["ORNEK_SIFRE"]  # asama_hesap.py ile aynı değer; depoda tutulmaz

facs = sql('select "Id","Name" from "Faculties" order by "Id"')
deps = sql('select "Id","Name","FacultyId" from "Departments" order by "FacultyId","Name"')
users = sql('''select u."Id",u."Title",u."FullName",u."Role",u."Email",u."StaffNo",coalesce(u."DepartmentId",0)
               from "Users" u where u."IsActive" order by u."FullName"''')
# ders sayıları: sorumlu (asistanda asistan) olduğu farklı ders kodu; bu dönem: 2026-2027 Güz
total = {int(u): int(n) for u, n in sql('''select ci."UserId", count(distinct c."Code") from "CourseInstructors" ci join "Courses" c on c."Id"=ci."CourseId" group by 1''')}
cur = {int(u): int(n) for u, n in sql('''select ci."UserId", count(*) from "CourseInstructors" ci join "Courses" c on c."Id"=ci."CourseId"
                                          where c."AcademicYear"='2026-2027' and c."Semester"=0 group by 1''')}
other = {}
for u, n in sql('''select ci."UserId", string_agg(distinct d."Name", ', ') from "CourseInstructors" ci join "Courses" c on c."Id"=ci."CourseId"
                   join "Departments" d on d."Id"=c."DepartmentId" join "Users" x on x."Id"=ci."UserId"
                   where c."DepartmentId" <> x."DepartmentId" group by 1'''):
    other[int(u)] = n

HEAD = ["Personel No", "Unvan", "Ad Soyad", "Rol", "E-posta (kullanıcı adı)", "Şifre", "Ders sayısı (toplam)", "2026-2027 Güz ders sayısı", "Başka bölümdeki dersleri"]
WID = [13, 16, 30, 17, 38, 11, 12, 13, 34]
thin = Side(style="thin", color="D6D3D1")
BORDER = Border(left=thin, right=thin, top=thin, bottom=thin)
H_FILL = PatternFill("solid", fgColor="EA580C")
DEAN_FILL = PatternFill("solid", fgColor="FDBA74")
HEAD_FILL = PatternFill("solid", fgColor="FFEDD5")
DEPT_FILL = PatternFill("solid", fgColor="F5F5F4")

wb = Workbook()
wb.remove(wb.active)
for fid, fname in facs:
    ws = wb.create_sheet(title=fname[:31].replace("/", "-"))
    ws["A1"] = fname
    ws["A1"].font = Font(bold=True, size=14)
    ws["A2"] = "Giriş adresi: sistemin giriş sayfası · Şifre bütün hesaplar için " + SIFRE + " · Dekan koyu turuncu, bölüm başkanları açık turuncu"
    ws["A2"].font = Font(italic=True, size=9, color="57534E")
    row = 4
    fdeps = [(int(i), n) for i, n, f in deps if int(f) == int(fid)]
    dean = [u for u in users if int(u[3]) == 0 and int(u[6]) in [d for d, _ in fdeps]]
    for did, dname in fdeps:
        ws.cell(row=row, column=1, value=dname).font = Font(bold=True, size=12)
        for c in range(1, len(HEAD) + 1):
            ws.cell(row=row, column=c).fill = DEPT_FILL
        row += 1
        for c, h in enumerate(HEAD, 1):
            cell = ws.cell(row=row, column=c, value=h)
            cell.font = Font(bold=True, color="FFFFFF")
            cell.fill = H_FILL
            cell.alignment = Alignment(horizontal="center", vertical="center", wrap_text=True)
            cell.border = BORDER
        ws.row_dimensions[row].height = 30
        row += 1
        people = sorted([u for u in users if int(u[6]) == did], key=lambda u: (ORDER[int(u[3])], u[2]))
        for uid, title, name, role, email, staff, _ in people:
            uid, role = int(uid), int(role)
            vals = [staff, title, name, ROLE[role], email, SIFRE, total.get(uid, 0), cur.get(uid, 0), other.get(uid, "")]
            fill = DEAN_FILL if role == 0 else HEAD_FILL if role == 3 else None
            for c, v in enumerate(vals, 1):
                cell = ws.cell(row=row, column=c, value=v)
                cell.border = BORDER
                if c in (1, 7, 8):
                    cell.alignment = Alignment(horizontal="center")
                if fill:
                    cell.fill = fill
                    cell.font = Font(bold=True)
            row += 1
        ws.cell(row=row, column=1, value="%d kişi" % len(people)).font = Font(italic=True, size=9, color="78716C")
        row += 2
    for i, w in enumerate(WID, 1):
        ws.column_dimensions[get_column_letter(i)].width = w
    ws.freeze_panes = "A4"
    ws.sheet_view.zoomScale = 100
wb.save(OUT)
print(OUT, "sayfa:", len(wb.sheetnames), "kişi:", len(users))
