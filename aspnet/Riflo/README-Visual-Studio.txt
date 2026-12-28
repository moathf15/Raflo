RIFLO — MVC + API in one ASP.NET Core project (.NET 10)
=======================================================

ما في المشروع
-------------
- Riflo.slnx / Riflo.csproj : مشروع واحد فيه الموقع (MVC) والـ API.
- Api/Controllers  : الـ API تحت /api (Auth, Licenses, Places, Campaigns, Plans, Pilgrim, Agency, Admin).
- Api/Models       : جداول قاعدة البيانات.
- Api/Data         : ApplicationDbContext.
- Api/Services     : المخطط (الجدول حول الصلوات)، مواقيت الصلاة، التحقق من الترخيص، رموز الانضمام، الدخول (JWT).
- Controllers      : صفحات الموقع. لا تفتح قاعدة البيانات أبدًا: كل صفحة تطلب بياناتها من الـ API.
- Models           : نماذج الصفحات.
- Views, wwwroot   : الصفحات والتصميم.
- Resources/i18n   : نصوص الواجهة بأربع لغات (العربية، الإنجليزية، الأردية، الإندونيسية).
- sql/create-database.sql : كل الجداول وبيانات أماكن المدينة في ملف واحد، بدون GO.

التشغيل في Visual Studio 2022 (17.14 أو أحدث) أو Visual Studio 2026
-------------------------------------------------------------------
1) قاعدة البيانات: تلقائية.
   أول ما تشغّل البرنامج ينشئ قاعدة Riflo وكل الجداول وأماكن المدينة بنفسه (إذا كانت ناقصة).
   - إن ظهر خطأ صلاحيات: حسابك في SQL Server لا يسمح بإنشاء قاعدة. عندها أنشئها يدويًا في SSMS:
       CREATE DATABASE Riflo COLLATE Arabic_100_CI_AS;
     ثم اختر قاعدة Riflo من القائمة (وليس master) وشغّل sql/create-database.sql.
   - لإيقاف الإنشاء التلقائي: "Database": { "AutoSetup": false } في appsettings.json.

2) افتح Riflo.slnx في Visual Studio.

3) الاتصال: في appsettings.json غيّر DefaultConnection لاسم السيرفر الظاهر في SSMS:
   - SQL Server Express:  Server=localhost\SQLEXPRESS;Database=Riflo;Trusted_Connection=True;TrustServerCertificate=True
   - نسخة عادية:          Server=localhost;Database=Riflo;Trusted_Connection=True;TrustServerCertificate=True

4) اضغط F5 (اختر https). أول مرة تفتح الصفحة الرئيسية تظهر صفحة «إنشاء حساب المدير»
   (على جهازك فقط ومرة واحدة) — اختر اسم المستخدم وكلمة المرور (8 أحرف على الأقل، فيها حرف ورقم).

5) الـ API: افتح /swagger لتجربة كل الواجهات. ابدأ بـ POST api/Auth/Login ثم اضغط Authorize والصق الـ token.

ملاحظات
-------
- مفتاح توقيع الدخول (Jwt:Key): إن تركته فارغًا يُنشأ مفتاح عشوائي ويحفظ في App_Data/keys/jwt.key.
  على الاستضافة ضعه في appsettings.Production.json (انظر appsettings.Production.example.json و SECURITY-SETUP.md).
- سجل الشركات المرخّصة (LicensedCompanies) يبدأ فارغًا: أضفه من لوحة المدير > سجل التراخيص (إضافة أو CSV).
  الحملة التي رقم ترخيصها في السجل توثَّق تلقائيًا، وغيرها ينتظر قرار المدير.
- صفحة الخصوصية مسودة وتحتاج مراجعة قانونية قبل الإطلاق.
