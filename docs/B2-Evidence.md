# B2-Evidence.md — دليل قبول وإثبات دفعة B2 (إدارة الفريق، محرر الجدول، التغطية، النشر، الإقفال)

**التاريخ:** 29 ديسمبر 2026  
**الفرع المحلي:** `feat/b2-schedule-management` (انطلاقًا من B1 المعتمد `d143508`)  
**النطاق:** دفعة **B2 فقط** مع الحفاظ الكامل على جميع مسارات واختبارات B1 (بدون B3–B5، بدون نشر خارجي، بدون رسائل مدفوعة، بدون Android SDK).

---

## 1. تحسينات ما قبل B2 والترحيلات

1. **إزالة تحذير `MSB3277` نهائيًا (دون إخفائه):** تم توحيد `Microsoft.EntityFrameworkCore.Relational` (`10.0.*`) صراحةً في `Jadwalak.Api.csproj` ← نتيجة `dotnet build Jadwalak.sln`: **`0 Warning(s), 0 Error(s)`**.
2. **حقل `employeeId` اختياري في `IdentityDto`:** تم تحديث `Contracts.cs` ليصبح `EmployeeId = null` اختياريًا في OpenAPI (`required: ['accountId','displayName','role','zone']`) مع اختبار JSON الفعلي (`B2_00`: موجود للمنقذ المرتبط، محذوف للمدير الإداري غير المرتبط).
3. **حارس عزل قاعدة الاختبار متعدد الطبقات:** يتحقق `B1TestFactory.ResetAndSeedAsync()` من العنوان المحلي (`127.0.0.1`/`localhost`)، ومن `current_database() == 'jadwalak_test'`، ومن `current_user != 'postgres'` قبل أي عملية تنظيف. بقيت `jadwalak_dev` وبيانات B1 فيها محفوظة بالكامل.
4. **الترحيل المرقم `0002_b2_management_schema`:** أضاف `default_required_per_shift`، `shift_template.is_active`، `schedule_period` (`policy_version_id`, `published_at`, `locked_at`, `locked_by_account_id`, `snapshot_json`, وقيد `EXCLUDE USING gist` `period_no_overlap`)، `coverage_window` (`period_id`, `work_date`, وقيد `coverage_window_no_overlap`)، `assignment` (`location_name_snapshot`, `cancelled_at`)، وتوسعة `notification` (`swap_id` nullable + `period_id`, `title_ar`, `body_ar`). تم اختبار كلٍ من الترقية فوق بيانات B1 قائمة وإنشاء قاعدة من الصفر.

---

## 2. عقد OpenAPI الموحّد (`Jadwalak-B2.openapi.yaml`)

- **إجمالي العمليات المفحوصة حيًا من `http://127.0.0.1:5055/openapi/v1.json`:** **40 / 40 عملية** (16 عملية B1 محفوظة كما هي + 24 عملية B2 جديدة) — **`Operation mismatches: []`**.
- **عدد المخططات المولّدة (`components.schemas`):** **62 مخططًا** متطابقًا.

---

## 3. نتائج جميع سيناريوهات القبول الـ 16 (`Jadwalak-B2.md` القسم 5)

| # | السيناريو | الاختبار / الدليل | النتيجة |
|---|---|---|---|
| **01** | المدير ينشئ موظفًا ويحدد أهليته (كود مكرر مرفوض، اسم مكرر مسموح، نطاق المشرف، حماية آخر مدير، إبطال الجلسات) | `B2_01_02_TeamPermissions_Scope_DuplicateCode_And_ForbiddenActions` | **نجاح ✅** |
| **02** | منقذ يطلب المسودة أو مشرف يغيّر دورًا أو نقطة خارج نطاقه → رفض `403` بلا أثر | `B2_01_02_TeamPermissions_Scope_DuplicateCode_And_ForbiddenActions` | **نجاح ✅** |
| **03** | نشر الأوليمبي قبل الإصلاح → رفض `422 COVERAGE_DEFICIT` مع تحديد `09:00–10:00` و`60` دقيقة عجز، والنافذة الفارغة تحسب `720` دقيقة عجز | `B2_03_04_OlympicDeficitBlocksPublish_PreviewFixSavePublish` | **نجاح ✅** |
| **04** | معاينة إضافة البديل (`previewOnly=true` بلا أثر) ثم حفظ (`0` عجز) ثم نشر → ظهور الوردية وإشعار منطقي واحد ورفع `revision` | `B2_03_04_OlympicDeficitBlocksPublish_PreviewFixSavePublish` | **نجاح ✅** |
| **05** | قوالب متجاورة (`09–15` + `15–21`)، ليلي `18–00` قبل راحة الغد مسموح، `22–04` مرفوض، ورفض أوقات DST غير الموجودة والملتبسة بتوقيت القاهرة | `B2_05_06_TimeRules_Overnight_DST_And_CrossPeriodWeeklyRest` | **نجاح ✅** |
| **06** | أسبوع سبت–جمعة يعبر فترتين: راحة واحدة سليمة، صفر أو اثنتان تنبيه، وأسبوع غير مكتمل يُوسم `incomplete_week` بلا حكم خاطئ | `B2_05_06_TimeRules_Overnight_DST_And_CrossPeriodWeeklyRest` | **نجاح ✅** |
| **07** | تعديل منشور دون سبب مرفوض (`422`)، ومع سبب يحفظ التعديل ويبقي الفترة `published` ويبلغ المتأثرين فقط | `B2_07_08_EditPublishedRequiresReason_And_InvalidatesOnlyAffectedSwap` | **نجاح ✅** |
| **08** | تعديل خانة عليها تبديل مفتوح يبطله (`invalidated`) ويحرر الحجزين مع إمكانية إعادة التبديل | `B2_07_08_EditPublishedRequiresReason_And_InvalidatesOnlyAffectedSwap` | **نجاح ✅** |
| **09** | اتصالان يعدّلان نفس النسخة بمفتاحين مختلفين: فائز واحد (`200`) و`409` للثاني **20 / 20 مرة متكررة** مع تحقق من اتصال ثالث | `B2_09_10_11_Concurrency20x_IdempotencyReplay_And_BatchRollback` | **نجاح ✅ (20/20)** |
| **10** | إعادة نفس الأمر بنفس `Idempotency-Key` تعيد نفس النتيجة بلا مضاعفة؛ وتغيير المحتوى بنفس المفتاح مرفوض (`409 KEY_REUSED`) | `B2_09_10_11_Concurrency20x_IdempotencyReplay_And_BatchRollback` | **نجاح ✅** |
| **11** | فشل متعمد (`IB2FaultInjector`) بعد أول تغيير في دفعة → تراجع كامل للتغييرات والنسخ والحجوزات والإشعارات | `B2_09_10_11_Concurrency20x_IdempotencyReplay_And_BatchRollback` | **نجاح ✅** |
| **12** | سباق اعتماد تبديل B1 بالتزامن مع تعديل B2 لنفس الخانة → نتيجة متسقة واحدة (`200` + `409`) بلا شاغلين ولا حجز عالق | `B2_12_Race_B1SwapApproval_Vs_B2PeriodEdit_ProducesOneConsistentOutcome` | **نجاح ✅** |
| **13** | إنهاء أهلية أو تعطيل موظف عليه وردية منشورة قادمة → معاينة الأثر (`/impact`) ومنع إفساد التغطية (`422`) | `B2_13_14_15_QualificationImpact_Lock_And_RestartPersistence` | **نجاح ✅** |
| **14** | قفل مبكر مرفوض (`422`) ثم نجاح القفل بعد نهاية الفترة، ورفض التعديل بعد القفل (`409 PERIOD_LOCKED`) مع بقاء الأرشيف مقروءًا | `B2_13_14_15_QualificationImpact_Lock_And_RestartPersistence` | **نجاح ✅** |
| **15** | إعادة تشغيل API دون بذر وتسجيل الدخول من جديد → حفظ الأرشيف والشاغلين ولقطة أسماء النقاط + استمرار جميع اختبارات B1 السبعة | `B2_13_14_15_QualificationImpact_Lock_And_RestartPersistence` + `B1AcceptanceTests` (7/7) | **نجاح ✅** |
| **16** | واجهات Flutter الأصلية بـ 3 جلسات متصفح مستقلة (مدير، مشرف، منقذ) + قياس التحديث التلقائي | اختبار المتصفح الحي على `http://127.0.0.1:8095` | **نجاح ✅ (1.50ث)** |

---

## 4. دليل اختبار الجلسات الثلاث الحقيقي في المتصفح (سيناريو 16)

تم تنفيذ السيناريو بـ **3 تبويبات متصفح مستقلة (`1280×800`)** على الشاشات الأصلية في `http://127.0.0.1:8095/#/login` ضد خادم `.NET 10 LTS` (`http://127.0.0.1:5055`) وقاعدة `jadwalak_dev`:

1. **المدير (`+201012013059`)** أنشأ المنقذ `LG-B2-01` (`عمر طارق حسان`) وأنشأ فترة `فترة اختبار B2` (`2027-01-15`) وهـيّأ النقاط الـ 5، ثم تحقق من رفض النشر (`HTTP 422`) لوجود `360 دقيقة عجز لمنقذ`:
   - [01_admin_team.png](evidence/b2-screenshots/01_admin_team.png) • [02_admin_period.png](evidence/b2-screenshots/02_admin_period.png)
2. **المنقذ أحمد (`+201012004500`)** تحقق أن المسودة لا تظهر له في `جدولي` (`Rev 4`):
   - [03_employee_before_publish.png](evidence/b2-screenshots/03_employee_before_publish.png)
3. **المشرف تامر (`+201012012425`)** رأى `LG-B2-01` في دليل `الفريق` ضمن نطاقه، ثم فتح `محرر الجدول (B2)` وعاين إضافة وردية أحمد (`360 ← 0 دقيقة عجز لمنقذ`) وحفظها (`صفر عجز مخطط`):
   - [04_supervisor_editor.png](evidence/b2-screenshots/04_supervisor_editor.png)
4. **المدير نشر الفترة** (`publishedAt = 2026-12-29T04:32:55.222Z`) ← ظهرت وردية `2027-01-15` (`الرئيسي • نسخة 1`) تلقائيًا في تبويب أحمد **بدون أي تحديث يدوي خلال `1.50` ثانية** (`Rev 4 → Rev 5`):
   - [05_employee_after_publish_auto.png](evidence/b2-screenshots/05_employee_after_publish_auto.png)

---

## 5. ملخص الأوامر واستهلاك القرص والقيود المتبقية

| التحقق | النتيجة |
|---|---|
| `dotnet build Jadwalak.sln` (`net10.0`) | **نجاح — 0 أخطاء، 0 تحذيرات** |
| `dotnet test Jadwalak.sln` (PostgreSQL 19.0 حقيقي) | **15 / 15 نجح (23 ثانية)** |
| `flutter analyze` | **0 مشاكل** |
| `flutter test` | **13 / 13 نجح** |
| `flutter build web` (قياسي، بدون `--no-tree-shake-icons`) | **نجاح (`build\web`)** |
| **مساحة القرص الحرة (C:)** | قبل B2: `35.406 GB` • بعد B2 وبناء الويب وبيانات الاختبار: `30.303 GB` (يشمل ذاكرة المتصفح المؤقتة وأدلة البناء) |

### القيود المتبقية (خارج نطاق B2)
- **B3–B5 مؤجلة كما هو مقرر:** الإجازات وحصصها والبدائل (B3)، الحضور والمرضي والتعليمات (B4)، استيراد وتصدير Excel الفعلي والتقارير التفصيلية والتنبيهات الخارجية (B5). تظهر بوضوح في الواجهة الحية كـ «غير متاح في هذه النسخة (B2)».
- **قناة OTP المحلية:** تظل عبر صندوق المطور المعزول (`.dev-otp-mailbox.json`) دون أي إرسال خارجي.
