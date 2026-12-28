# ريفلو — نسخة ASP.NET (MVC + API) مع SQL Server

تطبيق واحد فيه صفحات MVC وواجهات API:
- **المعتمر (شخص):** يسجّل، ويكتب رمز حملته فينضم ويرى رسالة الترحيب والبرنامج وباصه وزر «كلّم المرشد»، ويصنع جدولًا حول الصلوات وبرنامج الحملة.
- **الحملة:** تسجّل برقم الترخيص (يُتحقق منه تلقائيًا)، ثم تدير الرحلات والبرنامج والباصات والركاب، ولها رابط عام و QR، ولوحة بعدد الباصات والمقاعد والراكبين ومن بلا باص.
- **الإدارة:** توثّق التراخيص، وتصنع رمز الانضمام باسم الحملة مع رسالة ترحيب، وتدير سجل الشركات المرخّصة والمستخدمين والأماكن، وتصدّر CSV.
- أربع لغات: العربية والإنجليزية والأردية والإندونيسية (يمين-يسار تلقائي).

## المتطلبات
- .NET 8 SDK
- SQL Server 2019 أو 2022 (أو Express / LocalDB)

## قاعدة البيانات (بدون GO)
نفّذ الملفات بالترتيب في SSMS أو Azure Data Studio أو sqlcmd. كل ملف دفعة واحدة، ويمكن إعادة تنفيذه بأمان:

| الملف | يُنفّذ على | ماذا يفعل |
|---|---|---|
| `db/00_create_database.sql` | `master` | ينشئ قاعدة `Riflo` بترتيب عربي |
| `db/01_schema.sql` | `Riflo` | الجداول الخمسة عشر والقيود والفهارس |
| `db/02_seed.sql` | `Riflo` | المدينة و42 مكانًا (35 منشورًا) و126 ترجمة من ملف RIFLO v3.1 |

بـ sqlcmd:
```bash
sqlcmd -S localhost -E -i db/00_create_database.sql
sqlcmd -S localhost -E -d Riflo -f 65001 -i db/01_schema.sql
sqlcmd -S localhost -E -d Riflo -f 65001 -i db/02_seed.sql
```

جدول `LicensedCompanies` يبدأ فارغًا عمدًا: أضِف الشركات من قوائم وزارة الحج والعمرة المنشورة (صفحة «سجل التراخيص» في لوحة الإدارة، أو استيراد CSV بالأعمدة `license_number,name_ar,name_en,kind,source`).

## التشغيل
عدّل `ConnectionStrings:Riflo` في `src/Riflo.Web/appsettings.json` إن لزم، ثم أنشئ حساب المدير الأول عبر متغيرات بيئة (لا تكتب كلمة المرور في ملف):

```bash
export Bootstrap__AdminUserName=riflo.admin
export Bootstrap__AdminPassword='اختر-كلمة-قوية-فيها-رقم1'
dotnet run --project src/Riflo.Web
```
في Windows PowerShell: `$env:Bootstrap__AdminPassword='...'`.
يُنشأ المدير عند أول تشغيل فقط إن لم يوجد مدير. للإنتاج اضبط أيضًا `DataProtection__KeysPath` لمجلد دائم حتى لا تُسجَّل خروج الجلسات بعد كل نشر.

## الواجهات (API)
| الطريقة | المسار | الوصف |
|---|---|---|
| GET | `/api/accounts/username-available?userName=` | هل اسم المستخدم متاح |
| GET | `/api/accounts/me` | المستخدم الحالي |
| GET | `/api/licenses/check?number=` | هل الترخيص في السجل، وهل سُجّل بحساب |
| GET | `/api/places?lang=` | الأماكن المنشورة بلغة |
| GET | `/api/campaigns/{publicId}` | برنامج حملة موثّقة (بلا بيانات أعضاء) |
| POST | `/api/plans/preview` | جدول تجريبي بلا حفظ |
| GET | `/api/agency/summary` | أرقام الحملة (للحملة) |
| GET | `/api/admin/stats` | إحصاءات عامة (للمدير) |

## الاختبارات
```bash
dotnet test
```
اختبارات التكامل تعمل عند ضبط `RIFLO_TEST_SQL` (اتصال بخادم SQL يسمح بإنشاء قاعدة): تنشئ قاعدة مؤقتة من ملفات SQL نفسها، تختبر الأدوار والعزل بين الحملات والانضمام بالرمز، ثم تحذفها.

## إعادة توليد البيانات والترجمات
- الأماكن: `dotnet run --project tools/Riflo.SeedGen` يعيد كتابة `db/02_seed.sql` من `data/madinah`.
- نصوص الواجهة: `python3 tools/i18n/build.py` يعيد كتابة `src/Riflo.Web/Resources/i18n/*.json`.

## ملاحظات
- لا توجد واجهة حكومية عامة للتحقق من تراخيص شركات العمرة؛ التحقق التلقائي يطابق سجل `LicensedCompanies`، والباقي يراجعه المدير. الواجهة `ILicenseVerifier` قابلة للاستبدال إن فُتحت واجهة رسمية.
- البيانات الشخصية: اسم المستخدم والاسم الظاهر وكلمة المرور (مشفّرة) واللغة فقط. صفحة الخصوصية مسودة تحتاج مراجعة قانونية (نظام حماية البيانات الشخصية) قبل الإطلاق.
