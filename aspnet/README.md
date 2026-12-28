# ريفلو — ASP.NET Core 10 (MVC + API) مع SQL Server

تطبيق واحد فيه صفحات MVC وواجهات API:
- **المعتمر (شخص):** يسجّل، ويكتب رمز حملته فينضم ويرى رسالة الترحيب والبرنامج وباصه وزر «كلّم المرشد»، ويصنع جدولًا حول الصلوات وبرنامج الحملة.
- **الحملة:** تسجّل برقم الترخيص (يُتحقق منه تلقائيًا)، ثم تدير الرحلات والبرنامج والباصات والركاب، ولها رابط عام و QR، ولوحة بعدد الباصات والمقاعد والراكبين ومن بلا باص.
- **الإدارة:** توثّق التراخيص، وتصنع رمز الانضمام باسم الحملة مع رسالة ترحيب، وتدير سجل الشركات المرخّصة والمستخدمين والأماكن، وتصدّر CSV.
- أربع لغات: العربية والإنجليزية والأردية والإندونيسية (يمين-يسار تلقائي).

## البنية (مثل مشروع MULTI-PHONES)
```
Riflo/                       ← المشروع الذي تفتحه في Visual Studio (Riflo.slnx)
  Api/Controllers            ← الـ API تحت /api (Auth, Licenses, Places, Campaigns, Plans, Pilgrim, Agency, Admin)
  Api/Models                 ← الجداول
  Api/Data                   ← ApplicationDbContext
  Api/Services               ← المخطط، مواقيت الصلاة، الترخيص، رموز الانضمام، JWT
  Controllers                ← صفحات MVC: لا تفتح قاعدة البيانات، تطلب كل شيء من الـ API
  Models, Views, wwwroot, Resources/i18n
  sql/create-database.sql    ← كل الجداول والبيانات في ملف واحد بدون GO
  README-Visual-Studio.txt, SECURITY-SETUP.md
tests/Riflo.Tests            ← اختبارات الوحدة والتكامل على SQL Server
tools/                       ← مولّد البيانات (SeedGen)، مصادر SQL، نصوص اللغات
data/madinah                 ← ملف RIFLO v3.1 والترجمات
Riflo.dev.slnx               ← المشروع + الاختبارات + الأدوات
```

## التشغيل
الخطوات في `Riflo/README-Visual-Studio.txt`:
1. `CREATE DATABASE Riflo COLLATE Arabic_100_CI_AS;` ثم نفّذ `Riflo/sql/create-database.sql` على قاعدة Riflo.
2. افتح `Riflo/Riflo.slnx`، وعدّل `DefaultConnection` في `appsettings.json`، ثم اضغط F5.
3. أول فتح يعرض صفحة «إنشاء حساب المدير» (على نفس الجهاز ومرة واحدة).
4. `/swagger` يعرض كل الـ API (POST api/Auth/Login ثم Authorize).

## الدخول
- الموقع: كوكي آمن يحفظ رمز الـ API.
- الـ API: رمز JWT فقط (Authorization: Bearer)، ولا يقبل كوكي الموقع.
- تسجيل الخروج أو تغيير كلمة المرور أو إيقاف الحساب يبطل كل الرموز القديمة فورًا.

## الاختبارات
```bash
dotnet test Riflo.dev.slnx
```
اختبارات التكامل تعمل عند ضبط `RIFLO_TEST_SQL` (اتصال بخادم يسمح بإنشاء قاعدة): تنشئ قاعدة مؤقتة من `create-database.sql` نفسه مرتين، تختبر الأدوار والعزل والانضمام والجدول عبر الموقع والـ API، ثم تحذفها.
اختبار المتصفح الكامل: `tests/e2e-flow.js` (Playwright).

## إعادة توليد البيانات والترجمات
- `dotnet run --project tools/Riflo.SeedGen` يعيد كتابة `tools/sql/02_seed.sql` و`Riflo/sql/create-database.sql` من `data/madinah`.
- `python3 tools/i18n/build.py` يعيد كتابة `Riflo/Resources/i18n/*.json`.

## ملاحظات
- لا توجد واجهة حكومية عامة للتحقق من تراخيص شركات العمرة؛ التحقق التلقائي يطابق سجل `LicensedCompanies`، والباقي يراجعه المدير. الواجهة `ILicenseVerifier` قابلة للاستبدال إن فُتحت واجهة رسمية.
- البيانات الشخصية: اسم المستخدم والاسم الظاهر وكلمة المرور (مشفّرة) واللغة فقط. صفحة الخصوصية مسودة تحتاج مراجعة قانونية (نظام حماية البيانات الشخصية) قبل الإطلاق.
