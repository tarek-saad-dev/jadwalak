# جدولك | مرجع تنفيذ الخادم وقواعد التشغيل (B1)

**نسخة 1.0 المقترحة • 28 ديسمبر 2026 • Flutter + ASP.NET Core + PostgreSQL**

المرجع التنفيذي المحفوظ في `docs/Jadwalak-Backend.md`، مع عقد الواجهة الرسمي في `docs/contracts/Jadwalak-B1.openapi.yaml`.

## ملخص نطاق B1
- **قاعدة بيانات PostgreSQL حقيقية** مع امتداد `btree_gist` وقيود الاستبعاد `employee_no_overlap` و`slot_no_double_fill` على `employee_interval` و`swap_hold` الفريد على `assignment_id`.
- **16 عملية B1 تحت `/v1`** وفق عقد OpenAPI 3.0.3 (`auth/challenges`, `auth/verify`, `auth/logout`, `me`, `me/schedule`, `me/revision`, `assignments/{id}/swap-candidates`, `swaps` GET/POST, `swaps/{id}`, `swaps/{id}/reply`, `swaps/{id}/decision`, `swaps/{id}/cancel`, `notifications`, `notifications/{id}/read`, `roster`).
- **السيناريو المرجعي (القسم 3):**
  - الساعة المرجعية في الاختبارات: `2026-12-28 10:00 Africa/Cairo`، يوم العمل الخميس `2026-12-31`.
  - الخانة A (`الرئيسي 09–15`، أحمد، نسخة 4) والخانة B (`الأوليمبي 15–21`، محمد، نسخة 7).
  - أحمد يطلب → نسخة 1 وحجزان وإشعار لمحمد؛ محمد يقبل → نسخة 2 وصندوق المشرف؛ المشرف يعتمد → نسخة 3 وتبديل الخانتين (`A → محمد نسخة 5`، `B → أحمد نسخة 8`) مع تحديث الجلسات الثلاث وثبات النتيجة بعد إعادة تشغيل الخادم.
  - حقن خطأ متعمد بعد أول تعديل → تراجع كامل (Rollback) دون تغيير جزئي أو إشعار نجاح.
- **خارج نطاق B1:** B2–B5، إعادة التصميم، النشر الخارجي، الرسائل المدفوعة، بناء APK.
