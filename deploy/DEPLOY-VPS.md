# دليل نشر جدولك على VPS (Ubuntu + PostgreSQL + .NET 10 LTS + Nginx)

هذا الدليل مخصّص لتشغيل **جدولك** على VPS لينكس بأقل استهلاك موارد (~380 MB RAM) دون لمس أي قواعد بيانات أخرى (مثل DRVO).

---

## 1. تجهيز PostgreSQL (قاعدة ومستخدم معزولان)

```bash
sudo -u postgres psql <<'SQL'
CREATE ROLE jadwalak_prod_app WITH LOGIN PASSWORD 'CHANGE_THIS_STRONG_PASSWORD';
CREATE DATABASE jadwalak_prod OWNER jadwalak_prod_app;
\c jadwalak_prod
CREATE EXTENSION IF NOT EXISTS btree_gist;
SQL
```

---

## 2. تثبيت .NET 10 ASP.NET Core Runtime (فقط — بدون SDK)

```bash
sudo apt-get update
sudo apt-get install -y aspnetcore-runtime-10.0 nginx certbot python3-certbot-nginx
```

---

## 3. بناء الحزم محليًا على جهازك ورفعها للـ VPS

على جهاز Windows المحلي:
```powershell
# 1. Publish .NET 10 API for Linux x64
cd C:\Users\saadf\.gemini\antigravity\scratch\jadwalak\backend
dotnet publish src\Jadwalak.Api\Jadwalak.Api.csproj -c Release -o ..\dist\api

# 2. Build Flutter Web pointing to your live domain
$env:PATH = "C:\dev\flutter\bin;$env:PATH"
cd C:\Users\saadf\.gemini\antigravity\scratch\jadwalak
flutter build web --release --dart-define=JADWALAK_B1_API_URL=https://jadwalak.yourdomain.com/v1
```

ثم ارفع المجلدين (`dist/api` و `build/web`) عبر `scp` أو `rsync` إلى:
- `/opt/jadwalak/api`
- `/var/www/jadwalak/web`

---

## 4. ملف البيئة المحمي (`/etc/jadwalak/api.env`)

```bash
sudo mkdir -p /etc/jadwalak
sudo tee /etc/jadwalak/api.env >/dev/null <<'ENV'
ASPNETCORE_ENVIRONMENT=Production
JADWALAK_DB_CONNECTION=Host=127.0.0.1;Port=5432;Database=jadwalak_prod;Username=jadwalak_prod_app;Password=CHANGE_THIS_STRONG_PASSWORD
JADWALAK_ALLOWED_ORIGINS=https://jadwalak.yourdomain.com
ENV
sudo chmod 600 /etc/jadwalak/api.env
sudo chown www-data:www-data /etc/jadwalak/api.env
```

---

## 5. تشغيل الترحيلات وإنشاء أول حساب مدير حقيقي

```bash
cd /opt/jadwalak/api
sudo -u www-data env $(cat /etc/jadwalak/api.env | xargs) \
  dotnet Jadwalak.Api.dll --create-admin \
  --phone +2010XXXXXXXX \
  --password "STRONG_ADMIN_PASSWORD" \
  --name "مدير النظام"
```

---

## 6. تفعيل خدمة systemd و Nginx + HTTPS

```bash
sudo cp deploy/jadwalak-api.service /etc/systemd/system/jadwalak-api.service
sudo systemctl daemon-reload
sudo systemctl enable --now jadwalak-api
sudo systemctl status jadwalak-api

# تأكد من عمل /health
curl -s http://127.0.0.1:5055/health

# تفعيل Nginx وشهادة SSL المجانية
sudo cp deploy/nginx-jadwalak.conf /etc/nginx/sites-available/jadwalak
sudo ln -sf /etc/nginx/sites-available/jadwalak /etc/nginx/sites-enabled/jadwalak
sudo nginx -t && sudo systemctl reload nginx
sudo certbot --nginx -d jadwalak.yourdomain.com
```

---

## 7. النسخ الاحتياطي اليومي التلقائي (03:00 صباحًا)

```bash
sudo install -m 755 deploy/backup-jadwalak-db.sh /usr/local/bin/backup-jadwalak-db.sh
echo "0 3 * * * root /usr/local/bin/backup-jadwalak-db.sh >> /var/log/jadwalak-backup.log 2>&1" | sudo tee /etc/cron.d/jadwalak-backup
```

---

## 8. بناء نسخة Android APK مربوطة بالسيرفر مباشرة

بعد تفعيل الدومين وشهادة HTTPS، شغّل على جهازك المحلي:
```powershell
$env:PATH = "C:\dev\flutter\bin;$env:PATH"
cd C:\Users\saadf\.gemini\antigravity\scratch\jadwalak
flutter build apk --release --dart-define=JADWALAK_B1_API_URL=https://jadwalak.yourdomain.com/v1
```
ملف الـ APK الجاهز للتثبيت سيكون في:
`build\app\outputs\flutter-apk\app-release.apk`
