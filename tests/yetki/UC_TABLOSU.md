# API uçları yetki tablosu

Varsayılan politika (`Program.cs`, `FallbackPolicy`): `[AllowAnonymous]` olmayan her uç oturum ister (401).
Anonim uçlar yalnızca `POST /api/auth/login`, `POST /api/auth/forgot-password` ve `GET /api/health`
(birim testi `YetkiTests.Anonim_uclar_yalnizca_giris_ve_sifremi_unuttum` korur).

Oturum kapısı (`SessionGate`, belirteç doğrulamasında): şifre değişiminden önceki belirteçler ve **pasif/silinmiş hesabın**
belirteçleri 401. `MustChangePasswordMiddleware`: şifresini değiştirmemiş kullanıcı `/api/auth` dışında 403.
Rol kararları her zaman veritabanındaki rolle verilir (belirteçteki rol iddiası hiçbir yerde kullanılmaz).

Kısaltmalar (kontrol yeri):
- **Yaz**: `CourseAccessService.GetCourseAsync` / `GetExamAsync`: dersin sorumlusu ya da asistanı.
- **Oku**: `GetCourseForViewAsync` / `GetExamForViewAsync`: Yaz + kendi bölümünün başkanı + fakültenin dekanlığı (sınav raporu başkan/dekana yalnızca gönderildikten sonra).
- **Sor**: `EnsureResponsibleAsync`: yalnızca sorumlu (asistan değil).
- **Dekan**: `EnsureDeanAsync` / `RequireDeanAsync` / `EnsureDeanAsync` (OrganizationController) - veritabanındaki rol.
- **Başkan**: `EnsureUserManagerAsync` (AdminController) / `EnsureHeadDepartmentAsync` (DepartmentController) - veritabanındaki rol, kendi bölümü.
- **BB+D**: `EnsureViewerAsync` + `ResolveAsync` / `ViewerAsync`: başkan (yalnızca kendi bölümü, `departmentId` yok sayılır) ya da dekan (kendi fakültesi).
- **T**: `TermGuard.EnsureWritableAsync` (kapalı/arşiv dönemde 409 `TERM_CLOSED`), yetkiden sonra, yazmadan önce. İleti tek yerde (`TermGuard.MessageFor`) veritabanındaki role göre: öğretim elemanı/asistan "dersin bölüm başkanından dönemi açtırmasını isteyin", bölüm başkanı "dekanlıktan dönemin açılmasını isteyin" (dönemleri yalnızca Dekanlık açar), dekan "önce dönemi açın"; arşivde "arşivlenmiştir". Dersin hiçbir verisi kapalı dönemde değişmez; okuma uçları, rapor gönderme ve revizyon isteme açık kalır.
- "Önce?" sütunu: yetki denetimi her veritabanı yazımından, dosya işleminden ve YZ çağrısından önce mi. **(düzeltildi)** bu dalda değişen yer.

## AuthController `api/auth`
| Uç | Kim | Kontrol | Önce? |
|---|---|---|---|
| POST login | herkes | AllowAnonymous, hız sınırı | - (başarısız giriş yalnızca denetim kaydı) |
| GET me | oturum | yalnızca kendi kaydı | evet |
| POST change-password | oturum | mevcut şifre doğrulanır | evet |
| PUT email | oturum | mevcut şifre doğrulanır | evet |
| POST forgot-password | herkes | AllowAnonymous, hız sınırı; aynı yanıt | - (talep kaydı tasarım gereği) |

## AdminController `api/admin`
| Uç | Kim | Kontrol | Önce? |
|---|---|---|---|
| GET password-requests | Başkan | Başkan + `CanManage` süzgeci | evet |
| POST password-requests/{id}/approve, /reject | Başkan (kendi bölümünün öğr. el./asistanı) | Başkan + `EnsureCanManage(req.User)` | evet |
| GET users/{id}/temp-password | Başkan (kendi bölümü) | Başkan + `EnsureCanManage` | evet (yalnızca denetim kaydı) |
| POST users/{id}/reset-password | Başkan (kendi bölümü) | Başkan + `EnsureCanManage` | evet |
| GET users | Başkan | Başkan + süzgeç | evet |
| POST users | Başkan (yalnızca Instructor/Assistant, kendi bölümü) | Başkan + rol + `ResolveDepartmentAsync` | evet |
| PUT users/{id} | Başkan (kendi bölümü ya da kendisi) | Başkan + `EnsureCanManage(allowSelf)` | evet |
| PUT users/{id}/role | Başkan (Instructor ⇄ Assistant) | Başkan + `EnsureCanManage` | evet |
| PUT users/{id}/courses | Başkan (kendi bölümünün dersleri) | Başkan + `EnsureCanManage` + ders bölümü + T (ataması değişen her ders) **(eklendi)** | evet |
| DELETE users/{id} | Başkan (kendi bölümü) | Başkan + `EnsureCanManage`; pasifleştirmede oturum kapısı sıfırlanır **(düzeltildi)** | evet |
| POST users/{id}/activate | Başkan (kendi bölümü) | Başkan + `EnsureCanManage` | evet |
| GET courses | Başkan | Başkan, kendi bölümü | evet |
| GET grading, PUT grading/weights, POST/PUT/DELETE grading/schemes…, POST …/activate | Dekan | Dekan (veritabanı rolü) **(düzeltildi: önce belirteç rolü)** | evet |
| GET/POST/PUT/DELETE optical-layouts…, POST …/activate | Dekan | Dekan (veritabanı rolü) **(düzeltildi)** | evet |

## AssistantsController `api/courses/{courseId}/assistants`
| Uç | Kim | Kontrol | Önce? |
|---|---|---|---|
| GET | dersi görebilen | Oku | evet |
| GET candidates | sorumlu ya da dersin bölüm başkanı | Oku + `CanManageAssistants` | evet |
| POST | sorumlu ya da dersin bölüm başkanı | Oku + `CanManageAssistants` + T + `CheckAssistantAssignment` | evet |
| DELETE {userId} | sorumlu ya da dersin bölüm başkanı | aynı; kayıt `courseId+userId+Assistant` ile aranır | evet |

## AuditController `api/audit`, `api/admin/audit`
| Uç | Kim | Kontrol | Önce? |
|---|---|---|---|
| GET, GET filters | oturum (kapsam role göre) | `AuditScope.Build` (veritabanı rolü); `departmentId` süzgeci yalnızca dekana | evet |
| GET export | aynı | aynı; dışa aktarma denetim kaydına yazılır | evet |

## BackupController `api/admin/backups`
| Uç | Kim | Kontrol | Önce? |
|---|---|---|---|
| GET | Dekan | Dekan | evet |
| POST | Dekan | Dekan + kullanılabilirlik | evet |
| GET {name}/download | Dekan | Dekan + `IsBackupName` (yol geçişi yok) | evet |
| POST {name}/restore | Dekan | Dekan + kullanılabilirlik + `IsBackupName` | evet |
| POST upload | Dekan | Dekan, dosya kaydedilmeden önce (gövde çerçeve tarafından okunur, uygulama kodu dokunmaz) | evet |
| PUT schedule | Dekan | Dekan | evet |

## BolognaController `api/admin/bologna`
| Uç | Kim | Kontrol | Önce? |
|---|---|---|---|
| GET compare | Dekan (tümü) / Başkan (kendi bölümünün kodları) | `AllowedCodesAsync` (veritabanı rolü) | evet |
| POST apply | aynı | aynı, kodlar süzülür | evet |

## CoursesController `api/courses`
| Uç | Kim | Kontrol | Önce? |
|---|---|---|---|
| GET years, GET | oturum | yalnızca kullanıcının dersleri | evet |
| GET {id} | dersi görebilen | Oku | evet |
| POST | kimse (eski uç) | her zaman 403 | evet |
| PUT {id} | sorumlu | Sor + T; bölüm değişikliği yalnızca bölüm başkanı (öğretim elemanı farklı bölümde 403; bölümü boş eski derste yalnızca kendi bölümü) **(eklendi)** | evet |
| DELETE {id} | sorumlu | Sor + T **(eklendi)** | evet |
| POST {id}/exams | sorumlu/asistan | Yaz + T | evet |
| PUT {id}/exams/{examId}/parent-weight | sorumlu/asistan | Yaz + T; sınav `examId && CourseId == id` ile aranır (başka dersin sınavı 404) | evet |
| GET {id}/outcomes | dersi görebilen | Oku; katalogdan çıktı doldurma (yazma) yalnızca dersi verenlerde **(düzeltildi: başkan/dekan bakışı yazıyordu)** | evet |
| POST/PUT/DELETE {id}/outcomes…, PUT {id}/outcome-threshold, POST {id}/outcomes/bologna | sorumlu/asistan | Yaz + T **(eklendi)**; çıktı `CourseCode` ile aranır | evet |

## DepartmentController `api/department`
| Uç | Kim | Kontrol | Önce? |
|---|---|---|---|
| GET list, GET catalog, GET bologna-sync/status, GET overview | BB+D | `EnsureViewerAsync` + `ResolveAsync` (başkanın `departmentId`'si yok sayılır) | evet |
| POST bologna-sync, POST bologna-sync/retry-outcomes, PUT bologna-url | Başkan | `EnsureHeadDepartmentAsync`, arka plan işi başlatılmadan önce | evet |
| PUT catalog/courses/{id} | Başkan | Başkan; katalog dersi `DepartmentId` ile aranır | evet |
| POST catalog/courses/{catalogId}/open, POST courses, POST catalog/open-matched | Başkan | Başkan; atanacak kişiler kendi bölümünden | evet |
| PUT courses/{courseId}/instructors | dersin bölüm başkanı | `CanAssignInstructors` + T **(eklendi)** | evet |

## ExamsController `api/exams/{id}`
| Uç | Kim | Kontrol | Önce? |
|---|---|---|---|
| GET, GET answer-key, optical-lines, matching, grades, outcomes, question-files | sorumlu/asistan | Yaz | evet |
| DELETE | sorumlu/asistan | Yaz + T | evet |
| POST upload | sorumlu/asistan | Yaz + T, dosyalar işlenmeden önce | evet |
| PUT answer-key, matching, grades, outcomes | sorumlu/asistan | Yaz + T; satır/kayıt/çıktı id'leri sınavın kendi kayıtlarında doğrulanır | evet |
| POST projects | sorumlu/asistan | Yaz + T, dosya denetiminden önce **(sıra düzeltildi)** | evet |
| PUT/DELETE projects/{projectId} | sorumlu/asistan | Yaz + T; proje `exam.Projects` içinde aranır | evet |
| POST auto-match/parse, ai-pairs, outcomes | sorumlu/asistan | Yaz, YZ çağrısından önce | evet |

## OrganizationController `api`
| Uç | Kim | Kontrol | Önce? |
|---|---|---|---|
| GET organization/departments | oturum | yalnızca kendi fakültesi | evet |
| GET admin/organization (PUT admin/organization/faculty 13.12.2026 kaldırıldı: fakülte yalnızca yönetim panelinden) | Dekan | Dekan | evet |
| POST admin/departments | Dekan | Dekan, arka plan işi kayıttan sonra başlar | evet |
| PUT/DELETE admin/departments/{id}, PUT …/head | Dekan (kendi fakültesi) | Dekan + fakülte | evet |
| GET departments/{id}/catalog | Dekan (fakültesi) / bölümün başkanı | `CanViewDepartment` **(düzeltildi: her oturuma açıktı)** | evet |
| GET admin/head-candidates, GET admin/terms | Dekan | Dekan, fakülte süzgeci | evet |
| POST admin/terms/bulk | Dekan (kendi fakültesi) | Dekan + seçilen bölümlerin fakültesi **(düzeltildi)** | evet |
| PUT admin/terms/{id}/status | Dekan (kendi fakültesi) | Dekan + dönemin bölümünün fakültesi **(düzeltildi)** | evet |

## Rapor2Controller `api`
| Uç | Kim | Kontrol | Önce? |
|---|---|---|---|
| GET courses/{id}/term-report(.pdf/.docx/.xlsx), GET courses/{id}/comparison | dersi görebilen | Oku | evet (indirme yalnızca denetim kaydı) |
| GET department/report(.fmt) | BB+D | `ViewerAsync` + `CanViewDepartment`; başkanın `departmentId`'si yok sayılır | evet |
| GET faculty/report(.fmt) | Dekan | `ViewerAsync` + dekan | evet |

## ReportExportController `api`
| Uç | Kim | Kontrol | Önce? |
|---|---|---|---|
| GET exams/{id}/report.pdf/docx, students-report.*, outcomes-report.* | raporu görebilen | Oku (taslak rapor başkan/dekana kapalı); students-report yalnızca dersi verenlere, outcomes-report dekana kapalı; sınav raporu rol bazlı kırpılır (`ReportAccess`) **(eklendi)** | evet |
| GET courses/{id}/improvement-report.*, GET courses/{id}/improvement | dersi görebilen | Oku; yalnızca bu derse ait kayıtlar listelenir (`ImprovementAccessRules`) **(düzeltildi)** | evet |
| POST/PUT/DELETE courses/{id}/improvement… | sorumlu/asistan | Yaz + T **(eklendi)**; kayıt `CourseId == route id` ile aranır (başka dersin kaydı 404); `CourseId` boş eski kayıt: kod+yıl+dönem eşleşmesi ve yazıldığı bölüm (denetim kaydı) dersin bölümüyle aynı, bölüm bilinmiyorsa salt okunur (403) **(düzeltildi)** | evet |

## ReportsController `api`
| Uç | Kim | Kontrol | Önce? |
|---|---|---|---|
| GET exams/{id}/report, GET exams/{id}/report.xlsx | raporu görebilen | Oku | evet |
| POST exams/{id}/report/submit | yalnızca sorumlu | `ReportFlowService`: Oku + `IsResponsible` (asistan 403) | evet |
| POST exams/{id}/report/request-revision | dersin bölüm başkanı / dekan | Oku + dersi vermiyor | evet |
| POST exams/{id}/report/analysis | sorumlu/asistan | Yaz + T, YZ çağrısından önce | evet |
| PUT exams/{id}/report/analysis | sorumlu/asistan | Yaz + T | evet |
| GET courses/{id}/term | dersi görebilen | Oku; başkan/dekan bakışında dönem raporu gönderilmeden açılmaz, öğrenci satırları gelmez | evet |
| GET courses/{id}/term.xlsx, exams/{id}/report.xlsx | dersi verenler | Oku + öğrenci bazlı içerik (`ReportAccess.StudentLevel`) **(eklendi)** | evet |
| PUT exams/{id}/report/exemplars | sorumlu/asistan | Oku + Yaz; 0-5 **(eklendi)** | evet |
| GET courses/{id}/term-report/flow | dersi görebilen | Oku **(eklendi)** | evet |
| POST courses/{id}/term-report/submit | yalnızca sorumlu | Oku + `IsResponsible` + bütün sınav raporları gönderilmiş **(eklendi)** | evet |
| POST courses/{id}/term-report/request-revision | dersin bölüm başkanı / dekan | Oku + dersi vermiyor; not zorunlu **(eklendi)** | evet |

## ReportCenterController `api/report-center` [RAPOR]
| Uç | Kim | Kontrol | Önce? |
|---|---|---|---|
| GET inbox, accreditation(.pdf/.docx/.xlsx), alerts | bölüm başkanı (kendi bölümü), dekan (fakültesi; departmentId fakülte dışıysa 403) | `ScopeAsync` | evet |
| GET consistency, curriculum | yalnızca bölüm başkanı | `HeadOnlyAsync` | evet |
| GET faculty-compare, bottlenecks, kpi | yalnızca dekan | `DeanOnlyAsync` | evet |
| GET settings/grade-ranges | oturum | - | - |

## SinavController `api`
| Uç | Kim | Kontrol | Önce? |
|---|---|---|---|
| GET exams/{id}/grade-changes | raporu görebilen | Oku | evet |
| POST exams/{id}/grade-changes/{batchId}/undo | sorumlu/asistan | Yaz + T; değişiklikler `ExamId` ile süzülür | evet |
| POST exams/{id}/optical/reparse | sorumlu/asistan | Yaz + T | evet |
| GET courses/{id}/evaluation-plan, GET …/term/snapshots | dersi görebilen | Oku | evet |
| PUT/DELETE courses/{id}/evaluation-plan | sorumlu | Sor + T | evet |
| POST courses/{id}/term/finalize | sorumlu | Sor + T **(eklendi)** | evet |
| GET admin/rule-versions | Dekan | Dekan (veritabanı rolü) **(düzeltildi)** | evet |

## YzController `api`
| Uç | Kim | Kontrol | Önce? |
|---|---|---|---|
| GET ai/status | oturum | - | - |
| GET/PUT admin/yz-settings, GET/PUT admin/ai-models, GET/POST/DELETE admin/ai-keys…, GET admin/ai-log | Dekan | Dekan (veritabanı rolü) **(düzeltildi)** | evet |
| POST exams/{id}/answer-key/ai-parse | sorumlu/asistan | Yaz + T, YZ çağrısından önce | evet |
| PUT exams/{id}/suggestions/{suggestionId} | sorumlu/asistan | Yaz + T; öneri `ExamId` ile aranır | evet |
| PUT exams/{id}/evaluation | sorumlu/asistan | Yaz + T | evet |
