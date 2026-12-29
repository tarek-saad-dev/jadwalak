# B2-Runbook.md — دليل تشغيل وترحيل واختبار دفعة B2 محليًا

**الفرع المحلي:** `feat/b2-schedule-management`  
**البيئة المحلية:** Windows 11 • Flutter `3.50.4` • **.NET SDK `10.0.405` LTS** (`net10.0`، EF Core 10 + Npgsql 10، 0 تحذيرات بناء) • PostgreSQL `19.0` (منفذ `5432`)

---

## 1. تشغيل وإيقاف PostgreSQL 19.0 المحلي

```powershell
# التشغيل
$pgBin = "$env:USERPROFILE\scoop\apps\postgresql\current\bin"
$pgData = "$env:USERPROFILE\scoop\apps\postgresql\current\data"
& "$pgBin\pg_ctl.exe" -D $pgData -l "$pgData\postgres.log" start

# الإيقاف الآمن
& "$pgBin\pg_ctl.exe" -D $pgData stop -m fast
```

---

## 2. تطبيق الترحيلات المرقمة (`0001` + `0002`)

الترحيل المرقم `0002_b2_management_schema` إضافي وآمن بالكامل على بيانات B1 القائمة (لا يحذف ولا يعيد بذر `jadwalak_dev`):

```powershell
cd C:\Users\saadf\.gemini\antigravity\scratch\jadwalak\backend
dotnet run --project src\Jadwalak.Api -- --migrate
```

---

## 3. تشغيل وإيقاف خادم ASP.NET Core B1+B2 API (.NET 10 LTS)

```powershell
cd C:\Users\saadf\.gemini\antigravity\scratch\jadwalak\backend
$env:ASPNETCORE_ENVIRONMENT = 'Development'
dotnet run --project src\Jadwalak.Api --urls http://127.0.0.1:5055
```
- **مستند OpenAPI المولّد (40 عملية = 16 B1 + 24 B2):** `http://127.0.0.1:5055/openapi/v1.json`
- **العقد المرجعي:** [Jadwalak-B2.openapi.yaml](contracts/Jadwalak-B2.openapi.yaml)
- **الإيقاف:** `Ctrl+C` أو إنهاء عملية `Jadwalak.Api`.

---

## 4. تشغيل تطبيق Flutter Web المتصل بـ B1+B2

```powershell
cd C:\Users\saadf\.gemini\antigravity\scratch\jadwalak
flutter build web
```
- **الرابط المحلي المشغّل حاليًا:** `http://127.0.0.1:8095/#/login`
- **الحسابات التجريبية لسيناريو الجلسات الثلاث:**
  - المدير (`admin`): `+201012013059` (م. شريف عبد الله سالم)
  - المشرف (`supervisor`): `+201012012425` (تامر سامي النجار)
  - المشرف بنطاق جزئي (`supervisor`): `+201012012742` (هشام فؤاد المنشاوي)
  - المنقذ (`employee`): `+201012004500` (أحمد محمود الشناوي)
- **الإيقاف:** إنهاء عملية `node` التي تخدم المنفذ `8095` والمنفذ `5056`.

---

## 5. أوامر التحقق الكاملة

```powershell
# الخادم (.NET 10 LTS + PostgreSQL 19.0 حقيقي على jadwalak_test المعزولة)
cd C:\Users\saadf\.gemini\antigravity\scratch\jadwalak\backend
dotnet build Jadwalak.sln
dotnet test Jadwalak.sln

# واجهة Flutter (البناء القياسي بدون --no-tree-shake-icons)
cd C:\Users\saadf\.gemini\antigravity\scratch\jadwalak
flutter analyze
flutter test
flutter build web
```
