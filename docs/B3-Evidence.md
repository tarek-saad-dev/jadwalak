# B3-Evidence.md — دليل قبول وإثبات دفعة B3 (الإجازات والحصص والبدائل)

**التاريخ:** 29 ديسمبر 2026  
**فرع البداية:** `feat/b2-schedule-management` (`1c62b24`)  
**فرع التسليم المحلي:** `feat/b3-leaves-quotas`  
**النطاق:** دفعة **B3 فقط** مع الحفاظ الكامل على B1 وB2 وبيانات `jadwalak_dev` (بدون B4–B5، بدون نشر خارجي، بدون APK، بدون رسائل مدفوعة).

---

## 1. استكمال نقاط التحقق من B2 (القسم 1 من `Jadwalak-B3.md`)

- **صلاحية النشر (مشرف كامل النطاق مقابل مشرف جزئي):** مثبتة آليًا في `B2_03_04_OlympicDeficitBlocksPublish_PreviewFixSavePublish` (المشرف `هشام` محدود النطاق يُرفض بـ `403 INCOMPLETE_SCOPE`، والمشرف `تامر` بعد استكمال النطاق ينشر الفترة المرجعية `2027-01-09..2027-01-23` بنجاح).
- **الفترة المرجعية 9–23 يناير 2027 بنقص 60 دقيقة (09:00–10:00) في الأوليمبي:** مثبتة في `B2_03_04_OlympicDeficitBlocksPublish_PreviewFixSavePublish` (رفض النشر مع تحديد `09:00` و`60` دقيقة عجز، ثم معاينة `previewOnly=true` بلا أثر، ثم الحفظ والنشر، ثم ظهور الوردية وإشعار واحد للمنقذ).
- **منع الكتابة أثناء انقطاع الشبكة:** مفعّل في `B1LiveController` (`isOffline = true` يعطّل جميع أزرار الكتابة ويعيد المزامنة تلقائيًا عبر `refreshAll` عند عودة الخادم).

---

## 2. الترحيل المرقم `0003_b3_leaves_quotas_schema` وعقد OpenAPI (52 عملية)

- **الجداول والقيود المضافة (إضافية فوق `0001` و`0002`):**
  - `leave_quota` (`UNIQUE (facility_id, work_date, leave_type)`، `max_count >= 0`، `version`)
  - `leave_request` مع **قيد فريد جزئي** `uq_leave_request_live_emp_day ON (facility_id, employee_id, work_date) WHERE status IN ('pending','approved')` لمنع وجود أكثر من طلب حي للموظف في اليوم نفسه
  - `leave_impact`، `leave_reversal` (مع قيد فريد جزئي لطلب عدول معلق واحد)، `leave_request_event`، وحقل `notification.leave_id`
- **تطبيق الترحيل على `jadwalak_dev`:** نجح في `129ms` مع الحفاظ الكامل على جميع بيانات B1 وB2.
- **عقد OpenAPI:** [Jadwalak-B3.openapi.yaml](contracts/Jadwalak-B3.openapi.yaml) — فُحص حيًا من `http://127.0.0.1:5055/openapi/v1.json`: **52 / 52 عملية** (`16` B1 + `24` B2 + `12` B3)، **`Operation mismatches: []`**، **`83` مخطط Schema**.

---

## 3. نتائج جميع سيناريوهات القبول الـ 20 (`Jadwalak-B3.md` القسم 6)

| # | الحالة | الاختبار / الدليل | النتيجة |
|---|---|---|---|
| **01** | حصة غير مضبوطة (`unconfigured`) ثم صفر (`zero`) ثم مقعد واحد (`available`) | `B3_01_02_03_QuotaStates_InvalidDays_And_48HourBoundary` | **نجاح ✅** |
| **02** | راحة أو فراغ أو مسودة أو يوم مقفل → رفض دون تغيير الحصة | `B3_01_02_03_QuotaStates_InvalidDays_And_48HourBoundary` | **نجاح ✅** |
| **03** | 48 ساعة بالضبط (عادي) ثم أقل بثانية (طارئ بسبب إلزامي) | `B3_01_02_03_QuotaStates_InvalidDays_And_48HourBoundary` | **نجاح ✅** |
| **04** | موظفان يتسابقان على آخر مقعد في نفس اللحظة (**20× متكرر** مع حاجز بدء وقراءة ثالثة) | `B3_04_05_06_07_Concurrency20x_DuplicateSelf_EmergencyFull_And_QuotaGuard` | **نجاح ✅ (20/20)** |
| **05** | تكرار طلب نفس الموظف من جلستين متزامنتين → طلب حي واحد وحجز واحد | `B3_04_05_06_07_Concurrency20x_DuplicateSelf_EmergencyFull_And_QuotaGuard` | **نجاح ✅** |
| **06** | طارئ مع امتلاء الحصة → مسار منفصل (`quotaId=null`) لا يغيّر المتاح | `B3_04_05_06_07_Concurrency20x_DuplicateSelf_EmergencyFull_And_QuotaGuard` | **نجاح ✅** |
| **07** | خفض السقف تحت المحجوز → رفض `422 QUOTA_BELOW_RESERVED` وبقاء الطلبات | `B3_04_05_06_07_Concurrency20x_DuplicateSelf_EmergencyFull_And_QuotaGuard` | **نجاح ✅** |
| **08** | رفض المشرف وسحب الموظف المتزامنان → انتقال نهائي واحد وتحرير مقعد واحد | `B3_08_09_10_RejectVsWithdrawRace_ExpiryAtStart_And_EditInvalidatesLeave` | **نجاح ✅** |
| **09** | انتهاء عند بداية الشفت مع تأخر العامل → `409 EXPIRED` وتثبيت الانتهاء وتحرير الحصة | `B3_08_09_10_RejectVsWithdrawRace_ExpiryAtStart_And_EditInvalidatesLeave` | **نجاح ✅** |
| **10** | تعديل تكليف عبر B2 بعد الطلب → إبطال المتأثر فقط وبقاء غير المتأثر | `B3_08_09_10_RejectVsWithdrawRace_ExpiryAtStart_And_EditInvalidatesLeave` | **نجاح ✅** |
| **11** | إجازة لا تخلق عجزًا (فائض) → اعتماد دون بديل صوري وعدم خصم المقعد مرتين | `B3_11_12_13_14_Surplus_MultiShiftPartialBlocked_Ineligible_And_RollbackRetry` | **نجاح ✅** |
| **12** | شفتان يحتاجان بديلين وتغطية واحد فقط → منع الاعتماد الجزئي (`422`) وبقاء الطلب معلقًا | `B3_11_12_13_14_Surplus_MultiShiftPartialBlocked_Ineligible_And_RollbackRetry` | **نجاح ✅** |
| **13** | بديل غير مؤهل أو في راحة أو لديه تعارض → رفض من الخادم (`422`) | `B3_11_12_13_14_Surplus_MultiShiftPartialBlocked_Ineligible_And_RollbackRetry` | **نجاح ✅** |
| **14** | عطل متعمد (`IB3FaultInjector`) بعد أول بديل ثم إعادة محاولة → تراجع كامل ثم اعتماد واحد | `B3_11_12_13_14_Surplus_MultiShiftPartialBlocked_Ineligible_And_RollbackRetry` | **نجاح ✅** |
| **15** | سباق اعتماد تبديل B1 وإجازة لنفس الخانة → نتيجة متسقة واحدة ولا حجز عالق | `B3_15_16_Races_LeaveVsB1Swap_And_LeaveVsB2Edit` | **نجاح ✅** |
| **16** | سباق تعديل B2 وقرار إجازة على نفس التكليف → فائز واحد (`200` + `409`) | `B3_15_16_Races_LeaveVsB1Swap_And_LeaveVsB2Edit` | **نجاح ✅** |
| **17** | شفت ليلي ممتد من الأمس (`22:00–04:00`) → حفظ مقطع الأمس `[22:00, 00:00)` ومعالجة اليوم فقط | `B3_17_18_19_OvernightBoundary_PermissionsPrivacy_And_ReversalWorkflow` | **نجاح ✅** |
| **18** | منع الاعتماد الذاتي ومنع المشرف خارج النطاق ومنع قراءة سبب زميل (`403`) | `B3_17_18_19_OvernightBoundary_PermissionsPrivacy_And_ReversalWorkflow` | **نجاح ✅** |
| **19** | طلب عدول → رفض (بقاء المعتمد والحصة) → طلب ثانٍ وموافقة بخطة عودة (`withdrawn` وتحرير واحد دون إزاحة البديل) | `B3_17_18_19_OvernightBoundary_PermissionsPrivacy_And_ReversalWorkflow` | **نجاح ✅** |
| **20** | 3 جلسات متصفح مستقلة + تحديث تلقائي ≤ 10ث + إعادة تشغيل الخادم دون بذر | اختبار المتصفح الحي على `http://127.0.0.1:8095` + تحقق API وPostgreSQL بعد إعادة التشغيل | **نجاح ✅ (2.05ث / 2.18ث)** |

---

## 4. دليل اختبار الجلسات الثلاث وإعادة التشغيل (سيناريو 20)

نُفّذ السيناريو بـ **3 تبويبات مستقلة (`1280×800`)** على `2027-01-15` (يوم عمل منشور > 48 ساعة، `الرئيسي` يتطلب منقذًا واحدًا):
1. **المشرف تامر (`+201012012425`)** ضبط الحصة اليومية `2027-01-15` على `1` (`v1`) في `حصص الإجازات (B3)`:
   - [01_supervisor_quota.png](evidence/b3-screenshots/01_supervisor_quota.png)
2. **أحمد (`+201012004500`)** قدّم إجازة عادية على آخر مقعد (`pending`) وبقيت ورديته `الرئيسي (v1)` ثابتة في `جدولي`:
   - [02_ahmed_pending_unchanged.png](evidence/b3-screenshots/02_ahmed_pending_unchanged.png)
3. **المشرف تامر** وصل له الطلب تلقائيًا في `الموافقات` (`Rev 12`)، عاين الأثر (`0 ← 360 دقيقة عجز لمنقذ`)، اختار `محمد صلاح الدين علي (LG-002)` بديلًا، واعتمد في `2026-12-29T05:30:18.985Z`:
   - [03_supervisor_preview_modal.png](evidence/b3-screenshots/03_supervisor_preview_modal.png)
4. **التحديث التلقائي بدون تحديث يدوي:**
   - **تبويب محمد:** تحدّث تلقائيًا خلال **`2.05` ثانية** (`Rev 6 → Rev 7`) ليظهر تكليف `2027-01-15 • الرئيسي (v2) • 9:00 ص - 3:00 م` — [05_mohamed_replacement_auto.png](evidence/b3-screenshots/05_mohamed_replacement_auto.png)
   - **تبويب أحمد:** تحدّث تلقائيًا خلال **`2.18` ثانية** (`Rev 7 → Rev 8`) وأزال وردية العمل — [04_ahmed_after_approval_auto.png](evidence/b3-screenshots/04_ahmed_after_approval_auto.png)
   - **إصلاح لاحق للواجهة:** كشف الاختبار أن فلتر `_buildLiveB1Schedule` في `employee_schedule_screen.dart` كان يعرض `working` و`rest` فقط؛ أُضيف `leave` و`sick` لعرض بطاقة `إجازة معتمدة` وأُعيد بناء `flutter build web` بنجاح. (تعذر التقاط لقطة متصفح إضافية بعد هذا الإصلاح الطفيف فقط بسبب حد حصة `429 RESOURCE_EXHAUSTED` على وكيل المتصفح، بينما تم إثبات استعادة البيانات بعد إعادة تشغيل الخادم وPostgreSQL مباشرة عبر API و`psql`).
5. **إثبات الاستمرارية بعد إعادة تشغيل الخادم وPostgreSQL دون بذر:**
   - `GET /v1/me/schedule?from=2027-01-15&to=2027-01-15` لأحمد ← `state: leave`, `slots: 0`
   - `GET /v1/me/schedule?from=2027-01-15&to=2027-01-15` لمحمد ← `state: working`, `الرئيسي`, `v2`
   - `GET /v1/quotas?from=2027-01-15&to=2027-01-15` للمشرف ← `max=1`, `reserved=1`, `remaining=0`

---

## 5. نتائج الأوامر واستهلاك القرص والقيود المتبقية

| التحقق | النتيجة |
|---|---|
| `dotnet build Jadwalak.sln` (`net10.0`) | **0 أخطاء، 0 تحذيرات** |
| `dotnet test Jadwalak.sln` (PostgreSQL 19.0 حقيقي) | **21 / 21 نجح (31 ثانية)** (`7` B1 + `8` B2 + `6` B3) |
| `flutter analyze` | **0 مشاكل** |
| `flutter test` | **13 / 13 نجح** |
| `flutter build web` (قياسي، بدون `--no-tree-shake-icons`) | **نجاح (`build\web`)** |
| **مساحة القرص الحرة (C:)** | قبل B3: `30.300 GB` • بعد B3: `43.720 GB` (بعد تنظيف ملفات النظام المؤقتة تلقائيًا) |

### القيود المتبقية (خارج نطاق B3)
- **B4–B5 مؤجلة:** الحضور الفعلي والمرضي أثناء الوردية والحوادث والتعليمات (B4)، واستيراد/تصدير Excel الفعلي والتقارير التفصيلية والتنبيهات الخارجية (B5).
- **واجهة قرار العدول للمشرف:** المسار الخلفي `POST /v1/leave-reversals/{id}/decision` منفّذ ومختبَر بالكامل (`B3_17_18_19`) مع زر «طلب عدول عن الإجازة» في شاشة الموظف، بينما عرض قائمة طلبات العدول للمشرف في شاشة الموافقات يمكن إضافته كتحسين سريع في B4.
