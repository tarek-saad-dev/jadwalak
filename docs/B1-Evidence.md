# B1-Evidence.md — دليل قبول وإثبات دفعة B1 النهائي (.NET 10 LTS + الشاشات الأصلية + اختبار 3 جلسات)

**تاريخ التنفيذ:** 29 ديسمبر 2026  
**المساحة المحلية:** `C:\Users\saadf\.gemini\antigravity\scratch\jadwalak`  
**النطاق:** دفعة **B1 فقط** (بدون B2–B5، بدون نشر خارجي، بدون رسائل مدفوعة، بدون Android SDK/Emulator).

---

## 1. ترقية الخادم إلى .NET 10 LTS وفحص البيئة

| المكوّن | النسخة المعتمدة | الملاحظة |
|---|---|---|
| **.NET SDK (LTS)** | **`10.0.405`** (`net10.0`) | تم تثبيت النسخة الرسمية من Microsoft (`Microsoft.DotNet.SDK.10`) وترقية `Jadwalak.Api` و`Jadwalak.Api.Tests` بالكامل |
| **EF Core & Npgsql** | `10.0.15` / `10.0.16` | `Microsoft.AspNetCore.OpenApi`, `Microsoft.EntityFrameworkCore`, `Npgsql.EntityFrameworkCore.PostgreSQL`, `Microsoft.AspNetCore.Mvc.Testing` |
| **PostgreSQL** | `19.0` (Scoop، منفذ `5432`) | قواعد `jadwalak_dev` و`jadwalak_test` والترحيلات وقيود `btree_gist` محفوظة بالكامل دون فقدان بيانات |
| **Flutter / Dart** | `3.50.4` / `3.12.0` | بناء `flutter build web` القياسي بدون `--no-tree-shake-icons` |

---

## 2. ربط الشاشات الأصلية في Flutter بخادم B1 (دون الاعتماد على `/b1-live`)

تم إنشاء `lib/core/state/b1_live_provider.dart` (`B1LiveController` + تحديث تلقائي كل 4 ثوانٍ عبر `/v1/me/revision`) وربط **جميع شاشات التطبيق الأصلية** مباشرة بخادم B1 عند تسجيل الدخول الحقيقي (`session.isLiveB1 == true`) مع الحفاظ الكامل على التصميم العربي RTL ولوحة الألوان والتنقل:

| الشاشة الأصلية | الملف | المسار والعمليات الموصولة |
|---|---|---|
| **تسجيل الدخول ورمز OTP** | `lib/features/auth/presentation/login_screen.dart` | `POST /v1/auth/challenges` + `POST /v1/auth/verify`، مع فصل أزرار `وضع العرض المحلي (Demo Mode)` بوضوح |
| **هيكل التطبيق والهوية والخروج** | `lib/features/shared/widgets/app_shell.dart` | عرض هوية الخادم وشارة `B1 الحي • Rev N` وزر تحديث و`POST /v1/auth/logout` وإخفاء مبدّل الأدوار التطويري |
| **جدولي وتفاصيل الوردية وطلب التبديل** | `lib/features/employee/presentation/employee_schedule_screen.dart` | `GET /v1/me/schedule`، نافذة تفاصيل الوردية الأصلية، نافذة طلب التبديل عبر `GET /v1/assignments/{id}/swap-candidates` + `POST /v1/swaps` |
| **طلباتي وقبول/رفض/سحب التبديل** | `lib/features/employee/presentation/employee_requests_screen.dart` | `GET /v1/swaps?scope=mine`، `POST /v1/swaps/{id}/reply`، `POST /v1/swaps/{id}/cancel` |
| **صندوق مراجعة المشرف (الموافقات)** | `lib/features/supervisor/presentation/supervisor_approvals_screen.dart` | `GET /v1/swaps?scope=review`، `POST /v1/swaps/{id}/decision` |
| **لوحة المشرف والجدول المنشور** | `supervisor_dashboard_screen.dart` + `supervisor_schedule_screen.dart` | `GET /v1/roster?date=YYYY-MM-DD` وعداد الطلبات المعلّقة الحي |
| **صندوق الإشعارات** | `lib/features/employee/presentation/notifications_screen.dart` | `GET /v1/notifications` + `POST /v1/notifications/{id}/read` |
| **شاشات B2–B5 المؤجلة** | `employee_leaves`, `employee_announcements`, `supervisor_team`, `supervisor_announcements`, `admin_console` | تعرض صراحةً `غير متاح في هذه النسخة (B1)` دون أي رجوع صامت للـ Mock |

---

## 3. اختبار الجلسات الثلاث الحقيقي في المتصفح + إثبات إعادة التشغيل

تم تنفيذ الاختبار الحي باستخدام **3 جلسات متصفح مستقلة تمامًا** (`1280×800`) على الشاشات الأصلية في `http://127.0.0.1:8095/#/login` متصلة بخادم `.NET 10 LTS` (`http://127.0.0.1:5055`) وقاعدة PostgreSQL `jadwalak_dev` (`work_date = 2027-01-01`):

| الخطوة | الجلسة / المستخدم | الشاشة الأصلية | زمن التحديث التلقائي (بدون تحديث يدوي) | النتيجة والنسخة | اللقطة المحفوظة |
|---|---|---|---|---|---|
| **قبل الطلب** | جلسة 1 — أحمد (`+201012004500`) | `جدولي` | — | `الرئيسي (نسخة 4)` • `Rev 1` | [01_ahmed_before.png](evidence/b1-screenshots/01_ahmed_before.png) |
| **قبل الطلب** | جلسة 2 — محمد (`+201012006085`) | `جدولي` | — | `الأوليمبي (نسخة 7)` • `Rev 1` | [02_mohamed_before.png](evidence/b1-screenshots/02_mohamed_before.png) |
| **قبل الطلب** | جلسة 3 — المشرف تامر (`+201012012425`) | `اليوم` (Roster) | — | أحمد `الرئيسي v4`، محمد `الأوليمبي v7` • `Rev 1` | [03_supervisor_before.png](evidence/b1-screenshots/03_supervisor_before.png) |
| **إرسال الطلب** | جلسة 1 — أحمد | نافذة التبديل في `جدولي` | — | `POST /v1/swaps` (`ab5f52bd-...`, `pending_counterpart`, v1) | — |
| **تحديث تلقائي + قبول** | جلسة 2 — محمد | `طلباتي` | **4.16 ثانية** (≤ 10ث ✅) | ظهر الطلب تلقائيًا (`Rev 2`) ثم `قبول وإحالة للمشرف` (v2) | [04_mohamed_incoming_auto.png](evidence/b1-screenshots/04_mohamed_incoming_auto.png) |
| **تحديث تلقائي + اعتماد** | جلسة 3 — المشرف تامر | `الموافقات` | **8.46 ثانية** (≤ 10ث ✅) | ظهر الطلب تلقائيًا (`Rev 2`) ثم `اعتماد التبديل` (`approved`, v3) | [05_supervisor_pending_auto.png](evidence/b1-screenshots/05_supervisor_pending_auto.png) |
| **تحديث تلقائي بعد الاعتماد** | جلسة 1 — أحمد | `جدولي` | **4.28 ثانية** (≤ 10ث ✅) | تحوّل تلقائيًا إلى `الأوليمبي (نسخة 8)` • `Rev 4` | [06_ahmed_after_auto.png](evidence/b1-screenshots/06_ahmed_after_auto.png) |
| **التحقق بعد الاعتماد** | جلسة 2 — محمد | `جدولي` | تحديث تلقائي `Rev 4` | `الرئيسي (نسخة 5)` • شارة إشعارات `2` | [07_mohamed_after_auto.png](evidence/b1-screenshots/07_mohamed_after_auto.png) |
| **التحقق بعد الاعتماد** | جلسة 3 — المشرف تامر | `الموافقات` / `اليوم` | تحديث تلقائي `Rev 3` | صندوق المراجعة فارغ + Roster محدّث (`v5` / `v8`) | [08_supervisor_after_auto.png](evidence/b1-screenshots/08_supervisor_after_auto.png) |
| **إعادة تشغيل الخادم + إعادة دخول** | جلسة 1 — أحمد (بعد إيقاف وتشغيل `Jadwalak.Api` دون بذر) | `جدولي` | — | **`الأوليمبي (نسخة 8)` • `Rev 4` محفوظة بالكامل** | [09_ahmed_post_restart.png](evidence/b1-screenshots/09_ahmed_post_restart.png) |

### قراءة مباشرة من PostgreSQL (`jadwalak_dev`) بعد الجلسات الثلاث وإعادة التشغيل
```text
                  id                  | work_date  | version | location  |     display_name
--------------------------------------+------------+---------+-----------+----------------------
 10000000-0000-4000-8000-000000000001 | 2027-01-01 |       5 | الرئيسي   | محمد صلاح الدين علي
 10000000-0000-4000-8000-000000000002 | 2027-01-01 |       8 | الأوليمبي | أحمد محمود الشناوي

swap_request: ab5f52bd-f436-4907-b767-f4d3f5caacd6 | status=approved | version=3
audit_event: 3 | outbox_event: 5 | notification: 5
```

---

## 4. مقارنة OpenAPI المولّد (`openapi/v1.json`) مع العقد (`Jadwalak-B1.openapi.yaml`)

تم فحص المستند المولّد حيًا من `.NET 10` (`http://127.0.0.1:5055/openapi/v1.json`) مقابل `docs/contracts/Jadwalak-B1.openapi.yaml` آليًا على مستوى المسارات، الأفعال، `operationId`، رموز الاستجابة، المخططات (Schemas)، الحقول، والحقول الإلزامية:

- **العمليات (16/16):** تطابق كامل (`Operation mismatches: []`) لكل المسارات، `operationId` (`challenge`, `verify`, `logout`, `me`, `mySchedule`, `revision`, `candidates`, `requestSwap`, `listSwaps`, `getSwap`, `replySwap`, `decideSwap`, `cancelSwap`, `alerts`, `readAlert`, `roster`)، ورموز الاستجابة (`200` و`204` و`ProblemDto` للأخطاء `400/401/403/404/409/422/429`).
- **المخططات (23 Schema):** تطابق كامل لأسماء الحقول في جميع المخططات الـ 23 (`ProblemDto`, `ChallengeInDto`, `ChallengeDto`, `VerifyDto`, `IdentityDto`, `SessionDto`, `SlotDto`, `DayDto`, `ScheduleDto`, `RevisionDto`, `CandidateDto`, `CandidatesDto`, `NewSwapDto`, `ReplyDto`, `DecisionDto`, `CancelDto`, `StepDto`, `SwapDto`, `SwapsDto`, `AlertDto`, `AlertsDto`, `RosterEntryDto`, `RosterDto`).
- **الفروقات التوثيقية الطفيفة المرصودة فقط:**
  1. نسخة OpenAPI المولّدة في ASP.NET Core 10 هي `3.1.1` مقابل `3.0.3` في العقد (متوافق دلاليًا، والتمثيل الجاهز للـ JSON مطابق 100%).
  2. في المخطط المولّد لـ `IdentityDto` يظهر `employeeId` ضمن `required` بسبب كونه معامل record موضعي، بينما عند التسلسل الفعلي في JSON يُحذف الحقل تلقائيًا حين يكون `null` عبر `[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]` (مطابق لسلوك العقد وقت التشغيل).
  3. في العقد توجد `servers: [{ url: /v1 }]` بينما يدرج ASP.NET Core البادئة `/v1` مباشرة في مفاتيح `paths`.

---

## 5. نتائج الاختبارات الآلية وبناء Flutter Web القياسي وعزل قاعدة الاختبار

| الأمر | النتيجة | التفاصيل |
|---|---|---|
| `dotnet build Jadwalak.sln` | **نجاح (0 أخطاء)** | يستهدف `net10.0` (LTS) مع تحذير واحد غير مؤثر `MSB3277` بين `EF Core.Relational 10.0.15` و`10.0.16` |
| `dotnet test Jadwalak.sln` | **7 / 7 نجح** | يعمل على PostgreSQL 19.0 حقيقي (`jadwalak_test`) ويشمل: السيناريو الكامل وإعادة التشغيل، التراجع المتعمّد بعد أول تعديل، التزامن والسباق 20× متكرر، قيود `btree_gist` لمنع التداخل ومحرك التغطية (60→30 دقيقة)، الصلاحيات والنطاق والاعتماد الذاتي، عدم التكرار بـ `Idempotency-Key`، والتحقق من OpenAPI |
| `flutter analyze` | **0 مشاكل** | `No issues found!` |
| `flutter test` | **13 / 13 نجح** | جميع اختبارات الوحدة والواجهات ناجحة |
| **`flutter build web` (القياسي)** | **نجاح (بدون `--no-tree-shake-icons`)** | نجح البناء القياسي بالكامل (`CupertinoIcons.ttf` تقليص 99.7%، `MaterialIcons-Regular.otf` تقليص 98.9%). كان استخدام `--no-tree-shake-icons` في مراجعة الواجهة السابقة احترازًا غير ضروري فقط وتم الاستغناء عنه |

### إثبات عزل قاعدة الاختبار (`jadwalak_test` مقابل `jadwalak_dev`)
- أُضيف حارس صريح في `B1TestFactory.ResetAndSeedAsync()` يرفض التشغيل ويرمي `InvalidOperationException` إذا لم ينتهِ اسم قاعدة البيانات بـ `_test` أو إذا كان `jadwalak_dev`.
- تم التحقق عبر `psql` قبل وبعد تشغيل `dotnet test`: بقيت صفوف ونسخ `jadwalak_dev` متطابقة تمامًا (`6` تكليفات دون أي مساس).

---

## 6. القيود المتبقية قبل الانتقال إلى B2

- **مؤجل لـ B2–B5 بحسب خطة التسليم:** محرّر الجدول ونشر الفترات وقفلها وإدارة الموظفين والأهلية (B2)، الإجازات والحصص والبدائل (B3)، الحضور والمرضي والتعليمات (B4)، استيراد/تصدير Excel الفعلي والتنبيهات الخارجية (B5).
- **قناة التحقق (OTP):** تعمل محليًا عبر صندوق تطوير معزول (`.dev-otp-mailbox.json`) فقط؛ لا يُفعّل الإرسال الخارجي إلا بعد اعتماد قرار القناة (د٦).
- **مسار `/b1-live`:** أُبقي كمسار تشخيصي إضافي فقط، بينما تعتمد تجربة المستخدم الفعلية بالكامل على الشاشات الأصلية في التطبيق.
