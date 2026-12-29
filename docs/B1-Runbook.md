# B1-Runbook.md — دليل تشغيل وإيقاف واختبار دفعة B1 محليًا

**البيئة المحلية:** Windows 11 • Flutter `3.50.4` • .NET SDK `9.0.301` (ASP.NET Core 9 + EF Core 9 + Npgsql 9) • PostgreSQL `19.0` (عبر Scoop)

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
  - `jadwalak_dev` — قاعدة التطوير الدائمة (لا تُعاد تهيئتها عند بدء الخادم).
  - `jadwalak_test` — قاعدة الاختبارات المعزولة (تُعاد تهيئتها داخل اختبارات xUnit فقط).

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

## 3. تشغيل وإيقاف خادم ASP.NET Core B1 API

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

## 4. تشغيل تطبيق Flutter والوصول إلى وضع B1 الحقيقي

```powershell
cd C:\Users\saadf\.gemini\antigravity\scratch\jadwalak
flutter run -d chrome --web-port=8090
```
- **وضع العرض المحلي (Demo Mode):** `http://localhost:8090/#/supervisor/today` (معزول تمامًا بـ `MockJadwalakRepository`).
- **وضع خادم B1 الحقيقي (PostgreSQL):** `http://localhost:8090/#/b1-live` (متصل مباشرة بـ `http://127.0.0.1:5055/v1` دون أي رجوع صامت للبيانات الوهمية).
- **الحسابات التجريبية لسيناريو الجلسات الثلاث:**
  - أحمد (منقذ): `+201012004500`
  - محمد (منقذ): `+201012006085`
  - تامر (مشرف بنطاق المجمع): `+201012012425`
  - هشام (مشرف بنطاق الأوليمبي فقط — لاختبار رفض النطاق): `+201012012742`

---

## 5. أوامر التحقق والاختبارات الكاملة

```powershell
# اختبارات الخادم على PostgreSQL الحقيقي (بما في ذلك التزامن 20 مرة والتراجع وإعادة التشغيل)
cd C:\Users\saadf\.gemini\antigravity\scratch\jadwalak\backend
dotnet build Jadwalak.sln
dotnet test Jadwalak.sln

# فحص واختبارات وبناء Flutter Web
cd C:\Users\saadf\.gemini\antigravity\scratch\jadwalak
flutter analyze
flutter test
flutter build web --no-tree-shake-icons
```
