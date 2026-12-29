# B1-Evidence.md — أدلة التحقق والتسليم لدفعة B1

**التاريخ:** 29 ديسمبر 2026  
**المستودع المحلي:** `C:\Users\saadf\.gemini\antigravity\scratch\jadwalak`  
**الحالة:** B1 مكتملة ومُتحقَّق منها بالكامل (لم يبدأ B2–B5، ولا يوجد أي نشر خارجي).

---

## 1. ملخص البيئة وفرق مساحة القرص

| المكوّن | الإصدار / الحالة |
| --- | --- |
| **PostgreSQL** | `19.0` الرسمي (عبر Scoop، توقيت `Africa/Cairo`، امتداد `btree_gist` مفعّل في `jadwalak_dev` و`jadwalak_test`) |
| **.NET SDK** | `9.0.301` (مُعاد استخدامه محليًا دون تثبيت SDK مكرر؛ ASP.NET Core 9 + EF Core 9 + Npgsql 9.0.4) |
| **Flutter / Dart** | Flutter `3.50.4` (`stable`) / Dart `3.14.4` |
| **مساحة القرص قبل B1** | `40.80 GB` متاحة على `C:` (`43,804,594,176` bytes) |
| **مساحة القرص بعد B1** | `39.72 GB` متاحة على `C:` (`42,651,336,704` bytes) |
| **الفرق الفعلي (Disk Delta)** | **`1,099.8 MB` (~1.07 GB)** (يشمل PostgreSQL 19.0، حزم NuGet، ونواتج بناء .NET وFlutter Web) |

---

## 2. مطابقة عقد OpenAPI (`Jadwalak-B1.openapi.yaml`)

تم توليد مستند OpenAPI حيًا من الخدمة (`GET http://127.0.0.1:5055/openapi/v1.json`) ومطابقته مع العقد المرجعي المحفوظ في `docs/contracts/Jadwalak-B1.openapi.yaml`:

- **جميع المسارات الـ 15 (= 16 عملية تشمل GET وPOST على `/v1/swaps`) مطابقة 1:1:**
  - `/v1/auth/challenges` (`POST`), `/v1/auth/verify` (`POST`), `/v1/auth/logout` (`POST`, `204`)
  - `/v1/me` (`GET`), `/v1/me/schedule` (`GET`), `/v1/me/revision` (`GET`)
  - `/v1/assignments/{id}/swap-candidates` (`GET`)
  - `/v1/swaps` (`POST`, `GET`), `/v1/swaps/{id}` (`GET`), `/v1/swaps/{id}/reply` (`POST`), `/v1/swaps/{id}/decision` (`POST`), `/v1/swaps/{id}/cancel` (`POST`)
  - `/v1/notifications` (`GET`), `/v1/notifications/{id}/read` (`POST`, `204`)
  - `/v1/roster` (`GET`)
- **فروقات العقد الموثّقة:**
  - نُفّذت الخدمة على `.NET 9.0` (المثبّت محليًا `9.0.301`) بدل تثبيت `.NET 10 SDK` مكرر، وفق توجيه القسم 4 (*"Reuse compatible installations"*).
  - مسار `/v1/auth/logout` و`/v1/notifications/{id}/read` يُعيدان `204 NoContent` ويفرضان ترويسة `Idempotency-Key` بصيغة UUID.

---

## 3. قراءة مباشرة من قاعدة PostgreSQL (`jadwalak_dev`)

نتيجة الاستعلام المباشر عبر `psql` بحساب التطبيق المعزول `jadwalak_app`:

```text
                  id                  | location  | work_date  | version |        holder
--------------------------------------+-----------+------------+---------+----------------------
 10000000-0000-4000-8000-000000000001 | الرئيسي   | 2027-01-01 |       4 | أحمد محمود الشناوي
 10000000-0000-4000-8000-000000000002 | الأوليمبي | 2027-01-01 |       7 | محمد صلاح الدين علي
 10000000-0000-4000-8000-000000000003 | الرئيسي   | 2027-01-01 |       1 | كريم حسن عبد الرحمن
 10000000-0000-4000-8000-000000000004 | الرئيسي   | 2027-01-01 |       1 | كريم حسن عبد الرحمن
 10000000-0000-4000-8000-000000000005 | الأوليمبي | 2027-01-01 |       1 | زياد وائل عبد الفتاح
 10000000-0000-4000-8000-000000000006 | الأوليمبي | 2027-01-01 |       1 | يوسف طارق السعيد
(6 rows)
```

---

## 4. نتائج الاختبارات الآلية الفعلية (PostgreSQL الحقيقي + Flutter)

| الأمر | النتيجة | التفاصيل |
| --- | --- | --- |
| `dotnet build Jadwalak.sln` | **نجح (`0 Errors`)** | بناء نظيف للخادم والاختبارات |
| `dotnet test Jadwalak.sln` | **نجح (`6/6 Passed`، `14s`)** | ضد PostgreSQL 19.0 الحقيقي (`jadwalak_test`) بدون أي مزود ذاكرة |
| `flutter analyze` | **نجح (`No issues found!`)** | 0 أخطاء، 0 تحذيرات |
| `flutter test` | **نجح (`13/13 Passed`)** | جميع اختبارات خط الأساس للواجهة وقواعد Dart |
| `flutter build web --no-tree-shake-icons` | **نجح (`build\web`)** | Wasm dry run succeeded |

### تفصيل أدلة اختبارات B1 على PostgreSQL الحقيقي (`B1AcceptanceTests.cs`)
1. **سيناريو الجلسات الثلاث + إثبات إعادة التشغيل (`Section3_ThreeSessionScenario_And_RestartPersistence_Succeeds`):**
   - 3 جلسات Bearer مستقلة (أحمد، محمد، المشرف تامر) عبر `/v1/auth/challenges` و`/v1/auth/verify` وصندوق `DevOtpMailbox` المعزول (بلا تسريب للرمز في API أو السجلات).
   - قبل الطلب: الخانة A (أحمد، `v4`)، الخانة B (محمد، `v7`).
   - طلب أحمد (`v1`) ← قبول محمد (`v2` مع اختبار إعادة نفس `Idempotency-Key` ورفض اختلاف المحتوى بـ `409 KEY_REUSED` وثبات الجدول) ← اعتماد المشرف تامر (`v3`) ← تحول A إلى محمد (`v5`) وB إلى أحمد (`v8`) وتحرير الحجزين وتحديث `viewer_revision`.
   - **إعادة التشغيل:** إغلاق `WebApplicationFactory` بالكامل وتشغيل مثيل جديد تمامًا على نفس قاعدة `jadwalak_test` دون إعادة بذر ← إثبات بقاء الخانة A (محمد `v5`) والخانة B (أحمد `v8`).
2. **التراجع القسري في منتصف المعاملة (`Rule17_ForcedMidTransactionFailure_RollsBackCompletely_ThenRetrySucceeds`):**
   - حقن خطأ متعمّد عبر `ToggleableFaultInjector` بعد تعديل الخانة A (`v4 → v5`) وقبل تعديل الخانة B.
   - النتيجة: استجابة `500 INTERNAL_ERROR` وتراجع PostgreSQL الكامل ← بقاء A (أحمد `v4`) وB (محمد `v7`) والطلب `pending_supervisor v2` والحجزين دون أي أثر جزئي أو إشعار نجاح. بعد إزالة الخطأ نجحت إعادة المحاولة بالكامل (`v3 approved`).
3. **قيود الوقت والـ `btree_gist` والتغطية (`Rules_01_02_03_04_TimeOverlap_GiSTConstraint_And_CoverageEngine`):**
   - إدخال صف متداخل مباشرةً عبر `NpgsqlConnection` في `employee_interval` رُفض بقيد PostgreSQL `employee_no_overlap` (`SqlState 23P01`).
   - حساب العجز الموحّد أثبت `60` دقيقة عجز لمنقذ واحد ثم `30` دقيقة بعد تغطية النصف الثاني (`09:30–10:00`).
4. **رفض تداخل التبديل مع شفت ثالث (`Rule16_SwapCreatingOverlapWithThirdShift_IsRejected`):**
   - رُفض تبديل كريم (`09–15` و`15–21`) مع يوسف (`13–19`) بـ `422 OVERLAP`.
5. **سباق التزامن المكرر 20 مرة (`Rules_18_25_ConcurrencyRaces_20Iterations_ExactlyOneWinner`):**
   - استخدام `Barrier(2)` لإطلاق طلبين متزامنين متنافسين على نفس الخانتين في **20 تكرارًا متتاليًا**: النتيجة في كل مرة **20/20** فائز واحد (`200`) ورفض واحد (`409`) بلا أي تلوث بيانات.
6. **الصلاحيات والنطاق والانتهاء وإبطال الجلسة (`Rules_19_21_Authorization_Scope_Expiry_And_Logout`):**
   - رفض المنقذ من `/v1/roster` و`/v1/swaps?scope=review` (`403 FORBIDDEN`).
   - رفض طرف ثالث من الرد (`403 FORBIDDEN`).
   - رفض المشرف هشام (نطاق الأوليمبي فقط) من اعتماد تبديل يشمل الرئيسي (`403 FORBIDDEN`).
   - تقديم ساعة الاختبار إلى `expiresAt` ← رفض القرار المتأخر بـ `409 EXPIRED` وتسجيل الانتهاء.
   - استدعاء `POST /v1/auth/logout` (`204`) ← رفض الجلسة المبطلة فورًا بـ `401 Unauthorized`.

---

## 5. الملفات المُنشأة والمعدّلة في B1
- `docs/Jadwalak-Backend.md`, `docs/contracts/Jadwalak-B1.openapi.yaml`, `docs/B1-Runbook.md`, `docs/B1-Evidence.md`
- `backend/Jadwalak.sln`
- `backend/src/Jadwalak.Api/`: `Program.cs`, `Jadwalak.Api.csproj`, `appsettings.Development.json`, `Domain/{IClock,ApiProblemException,Contracts,CoverageEngine}.cs`, `Data/{Entities,JadwalakDbContext,B1SchemaMigrator,B1Seeder}.cs`, `Services/{DevOtpMailbox,AuthService,SwapAndScheduleService}.cs`, `Background/B1BackgroundWorker.cs`
- `backend/tests/Jadwalak.Api.Tests/`: `Jadwalak.Api.Tests.csproj`, `B1AcceptanceTests.cs`
- `lib/data/api/b1_api_client.dart`, `lib/features/b1_live/presentation/b1_live_screen.dart`, `lib/core/router/app_router.dart`, `lib/core/state/jadwalak_providers.dart`, `lib/features/auth/presentation/login_screen.dart`, `lib/features/shared/widgets/app_shell.dart`

---

## 6. القيود المتبقية والعناصر المؤجلة (خارج نطاق B1)
- **المؤجّل صراحةً إلى B2–B5:** إدارة الفترات والنشر والقفل (B2)، الإجازات والحصص (B3)، الحضور والتعليمات (B4)، استيراد/تصدير XLSX الحقيقي والتنبيهات الخارجية (B5).
- **لقطات المتصفح لثلاث نوافذ متزامنة:** تم التحقق الآلي الكامل من سيناريو الجلسات الثلاث وإعادة التشغيل برمجيًا عبر 3 عملاء HTTP مستقلين ضد PostgreSQL الحقيقي؛ والتطبيق مربوط حيًا عبر `/b1-live` للتجربة اليدوية بثلاث نوافذ متصفح مباشرةً الآن.
- **تحذير بناء غير مؤثر (`MSB3277`):** تباين إصدار ثانوي بين `Microsoft.EntityFrameworkCore.Relational 9.0.1` و`9.0.4` داخل مشروع الاختبارات (0 أخطاء، وجميع الاختبارات ناجحة).
