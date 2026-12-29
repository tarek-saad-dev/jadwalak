# B1-Runbook.md — دليل تشغيل وإيقاف واختبار دفعة B1 محليًا

**البيئة المحلية:** Windows 11 • Flutter `3.50.4` • **.NET SDK `10.0.405` LTS** (ASP.NET Core 10 + EF Core 10 + Npgsql 10) • PostgreSQL `19.0` (عبر Scoop)

---

## 1. تشغيل وإيقاف PostgreSQL 19.0 المحلي

- **التشغيل (في الخلفية):**
  ```powershell
  $pgBin = "$env:USERPROFILE\scoop\apps\postgresql\current\bin"
  $pgData = "$env:USERPROFILE\scoop\apps\postgresql\current\data"
  & "$pgBin\pg_ctl.exe" -D $pgData -l "$pgData\postgres.log" start
  ```
- **الإيقاف الآمن:**
  ```powershell
  & "$env:USERPROFILE\scoop\apps\postgresql\current\bin\pg_ctl.exe" -D "$env:USERPROFILE\scoop\apps\postgresql\current\data" stop -m fast
  ```
- **القواعد المعزولة (المالك: `jadwalak_app`):**
  - `jadwalak_dev` — قاعدة التطوير الدائمة (محمية بحارس صريح ضد إعادة التهيئة من الاختبارات، ولا تُعاد تهيئتها أبدًا عند بدء الخادم).
  - `jadwalak_test` — قاعدة الاختبارات المعزولة (تُعاد تهيئتها داخل اختبارات xUnit فقط، مع رفض فوري لأي اتصال لا ينتهي اسمه بـ `_test`).

---

## 2. الترحيل المرقم وبذر البيانات (Migrations & Seed)

الترحيل وبذر البيانات أوامر صريحة ومنفصلة تمامًا عن تشغيل الخادم (لا يُعاد البذر عند إعادة التشغيل):

```powershell
cd C:\Users\saadf\.gemini\antigravity\scratch\jadwalak\backend

# تطبيق الترحيلات المرقمة (0001_b1_initial_schema مع قيود btree_gist)
dotnet run --project src\Jadwalak.Api -- --migrate

# بذر بيانات B1 مرة واحدة فقط (يتخطى تلقائيًا إذا كانت القاعدة مبذورة)
dotnet run --project src\Jadwalak.Api -- --seed
```

---

## 3. تشغيل وإيقاف خادم ASP.NET Core B1 API (.NET 10 LTS)

- **التشغيل:**
  ```powershell
  cd C:\Users\saadf\.gemini\antigravity\scratch\jadwalak\backend
  $env:ASPNETCORE_ENVIRONMENT = 'Development'
  dotnet run --project src\Jadwalak.Api --urls http://127.0.0.1:5055
  ```
- **مستند OpenAPI المولّد من الخدمة:** `http://127.0.0.1:5055/openapi/v1.json`
- **صندوق رمز التحقق التطويري المعزول (لا يُطبع في السجلات ولا يعود في API):**  
  `backend\src\Jadwalak.Api\.dev-otp-mailbox.json`
- **الإيقاف:** `Ctrl+C` في نافذة الخادم (أو إيقاف عملية `Jadwalak.Api`).

---

## 4. تشغيل تطبيق Flutter والوصول إلى الشاشات الأصلية المتصلة بـ B1

- **تشغيل نسخة الويب المبنية (`build/web`) محليًا أو عبر `flutter run`:**
  ```powershell
  cd C:\Users\saadf\.gemini\antigravity\scratch\jadwalak
  flutter run -d chrome --web-port=8095
  ```
- **شاشة الدخول الأصلية (متصلة بـ B1 API على `http://127.0.0.1:5055`):**  
  `http://127.0.0.1:8095/#/login`
  - جميع الشاشات الأصلية (`جدولي`، `تفاصيل الوردية`، `طلب تبديل`، `طلباتي`، `الإشعارات`، `لوحة المشرف / اليوم`، `الجدول`، `الموافقات`) متصلة مباشرة بخادم PostgreSQL B1 مع تحديث تلقائي كل 4 ثوانٍ عبر `/v1/me/revision`، دون أي رجوع صامت للبيانات الوهمية.
  - الشاشات المؤجلة لـ B2–B5 (`الإجازات`، `التعليمات`، `الفريق`، `الإدارة`) تعرض بوضوح رسالة `غير متاح في هذه النسخة (B1)` في وضع الخادم الحي.
  - **وضع العرض المحلي (Demo Mode):** منفصل تمامًا عبر أزرار `وضع العرض المحلي (Demo Mode)` في شاشة الدخول ويستخدم `MockJadwalakRepository` المعزول فقط.
- **الحسابات التجريبية لسيناريو الجلسات الثلاث:**
  - أحمد (منقذ): `+201012004500`
  - محمد (منقذ): `+201012006085`
  - تامر (مشرف بنطاق المجمع): `+201012012425`
  - هشام (مشرف بنطاق الأوليمبي فقط — لاختبار رفض النطاق): `+201012012742`

---

## 5. أوامر التحقق والاختبارات الكاملة

```powershell
# اختبارات الخادم (.NET 10 LTS) على PostgreSQL الحقيقي (بما في ذلك التزامن 20 مرة والتراجع وإعادة التشغيل)
cd C:\Users\saadf\.gemini\antigravity\scratch\jadwalak\backend
dotnet build Jadwalak.sln
dotnet test Jadwalak.sln

# فحص واختبارات وبناء Flutter Web القياسي (دون --no-tree-shake-icons)
cd C:\Users\saadf\.gemini\antigravity\scratch\jadwalak
flutter analyze
flutter test
flutter build web
```
