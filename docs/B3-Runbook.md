# B3-Runbook.md — دليل تشغيل وترحيل واختبار دفعة B3 محليًا

**الفرع المحلي:** `feat/b3-leaves-quotas` (انطلاقًا من B2 `1c62b24`)  
**البيئة المحلية:** Windows 11 • Flutter `3.50.4` • **.NET SDK `10.0.405` LTS** (`net10.0`، 0 تحذيرات بناء) • PostgreSQL `19.0` (منفذ `5432`)

---

## 1. تشغيل وإيقاف PostgreSQL 19.0 المحلي

```powershell
$pgBin = "$env:USERPROFILE\scoop\apps\postgresql\current\bin"
$pgData = "$env:USERPROFILE\scoop\apps\postgresql\current\data"

# التشغيل
& "$pgBin\pg_ctl.exe" -D $pgData -l "$pgData\postgres.log" start

# الإيقاف الآمن
& "$pgBin\pg_ctl.exe" -D $pgData stop -m fast
```

---

## 2. تطبيق الترحيلات المرقمة (`0001` + `0002` + `0003`)

الترحيل `0003_b3_leaves_quotas_schema` إضافي وآمن على بيانات B1 وB2 القائمة (لا يمسح ولا يعيد بذر `jadwalak_dev`):

```powershell
cd C:\Users\saadf\.gemini\antigravity\scratch\jadwalak\backend
dotnet run --project src\Jadwalak.Api -- --migrate
```

---

## 3. تشغيل وإيقاف خادم ASP.NET Core B1+B2+B3 API (.NET 10 LTS)

```powershell
cd C:\Users\saadf\.gemini\antigravity\scratch\jadwalak\backend
$env:ASPNETCORE_ENVIRONMENT = 'Development'
dotnet run --project src\Jadwalak.Api --urls http://127.0.0.1:5055
```
- **مستند OpenAPI المولّد (52 عملية = 16 B1 + 24 B2 + 12 B3):** `http://127.0.0.1:5055/openapi/v1.json`
- **العقد المرجعي:** [Jadwalak-B3.openapi.yaml](contracts/Jadwalak-B3.openapi.yaml)
- **الإيقاف:** `Ctrl+C` أو إنهاء عملية `Jadwalak.Api`.

---

## 4. تشغيل تطبيق Flutter Web المتصل بـ B1+B2+B3

- **الرابط المحلي المشغّل حاليًا:** `http://127.0.0.1:8095/#/login`
- **الشاشات الأصلية المتصلة بـ B3:**
  - `الإجازات` (`/employee/leaves`): تقويم الإجازات وحالة الحصة وتقديم الطلب العادي/الطارئ.
  - `طلباتي` (`/employee/requests`): متابعة طلبات الإجازة، السحب، وطلب العدول عن إجازة معتمدة.
  - `الجدول → حصص الإجازات (B3)` (`/supervisor/schedule`): إعداد وتعديل سقف الحصص اليومية.
  - `الموافقات` (`/supervisor/approvals`): معاينة أثر العجز بالدقيقة واختيار البدائل لكل فجوة واعتماد/رفض الإجازة ذريًا.
  - `جدولي` (`/employee/schedule`): عرض حالة `إجازة معتمدة` والورديات البديلة بالتحديث التلقائي كل 4 ثوانٍ.
- **الإيقاف:** إنهاء عملية `node` التي تخدم المنفذ `8095` والمنفذ `5056`.

---

## 5. أوامر التحقق الكاملة

```powershell
cd C:\Users\saadf\.gemini\antigravity\scratch\jadwalak\backend
dotnet build Jadwalak.sln
dotnet test Jadwalak.sln

cd C:\Users\saadf\.gemini\antigravity\scratch\jadwalak
flutter analyze
flutter test
flutter build web
```
