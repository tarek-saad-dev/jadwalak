# Architecture.md — معمارية مشروع جدولك

## النمط المعماري: Feature-First Modular + Clean Repository Boundaries

تم تصميم المشروع بهيكلية **Feature-First** مع فصل واضح بين:
- **طبقة النواة (`lib/core/`)**: الثيم، الألوان، التوطين العربي، التوجيه (`GoRouter`)، محرك القواعد الزمنية (`CoverageEngine`, `SchedulingRules`)، وواجهات المستودعات (`JadwalakRepository`).
- **طبقة البيانات (`lib/data/mock/`)**: بيانات تجريبية غنية ومترابطة (29 منقذًا، 5 نقاط، 4 قوالب، جدول 15 يومًا، طلبات، تعليمات، حضور، سجل تدقيق، ودفعة استيراد Excel) وتنفيذ `MockJadwalakRepository` القابل للاستبدال بـ REST API.
- **طبقة الحالة (`lib/core/state/`)**: مزودات `Riverpod` تدير الجلسة، الدور النشط، وضع عدم الاتصال، الثيم، وحالة النظام الموحدة مع تحديث متسق وفوري بين الشاشات.
- **طبقة الميزات (`lib/features/`)**:
  - `auth/`: شاشة تسجيل الدخول ورمز التحقق OTP.
  - `employee/`: جدولي، تفاصيل الوردية، طلباتي، الإجازات، التبديل، التعليمات، الإشعارات، الملف الشخصي.
  - `supervisor/`: لوحة اليوم والتغطية اللحظية، إدارة الجدول، الحصص، مركز الموافقات، استبدال العجز، الفريق والحضور، التعليمات، التقارير، ومعاينة استيراد Excel.
  - `admin/`: إدارة المستخدمين، الأدوار والصلاحيات، النقاط والقوالب، سجل التدقيق، إعدادات النظام.
  - `shared/`: شريط التبديل التطويري للأدوار، حالات التحميل والفراغ والخطأ وعدم الاتصال، والمكونات المشتركة.

## محرك القواعد الموحّد (Single Rule Engine)

```
CoverageEngine.computeDayCoverage(location, date, windows, assignments)
  ├── Collect all window bounds + overlapping [start, end) intervals
  ├── Sort unique time points → Sweep-line segments [t_i, t_{i+1})
  ├── Count distinct qualified employees per segment
  ├── deficit = max(0, required - available)
  ├── deficitPersonMinutes += deficit * segmentMinutes
  └── Merge adjacent segments with identical (required, available)
```

- **فحص التداخل:** `A.start.isBefore(B.end) && B.start.isBefore(A.end)`.
- **نهاية منتصف الليل (`18:00–00:00`):** نهاية الحصص عند `00:00` اليوم التالي مستبعدة `[start, end)`، فلا تتقاطع مع راحة الغد.
- **حجز الإجازة:** فحص قاعدة 48 ساعة من بداية أول شفت؛ حجز المقعد فورًا في حالة `معلّق` دون خصم مزدوج عند الموافقة.
- **محاكاة التبديل:** إزالة الإسنادين مؤقتًا، فحص تداخل كل طرف مع باقي جدوله وأهليته، وحجز التكليفين ضد التبديلات المنافسة.

## التبديل المستقبلي إلى الخادم الحقيقي (`/v1`)

كل العمليات تمر عبر `JadwalakRepository` وواجهات عقود مطابقة لمسارات `/v1` في القسم 10 من `Jadwalak.md` (مع دعم مفاتيح `Idempotency-Key` وأرقام النسخ `version` لمنع تضارب التزامن `409`).
