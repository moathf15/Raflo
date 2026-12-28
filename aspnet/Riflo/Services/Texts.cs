using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;

namespace Riflo.Services;

/// <summary>Interface text in four languages from Resources/i18n/{lang}.json; missing keys fall back to English, then Arabic.</summary>
public class Texts
{
    public static readonly string[] Languages = { "ar", "en", "ur", "id" };
    public static readonly Dictionary<string, string> LanguageNames = new() { ["ar"] = "العربية", ["en"] = "English", ["ur"] = "اردو", ["id"] = "Bahasa Indonesia" };
    private readonly ConcurrentDictionary<string, Dictionary<string, string>> _dicts = new();
    private readonly string _dir;

    public Texts(IWebHostEnvironment env) => _dir = Path.Combine(env.ContentRootPath, "Resources", "i18n");

    public Dictionary<string, string> For(string lang) => _dicts.GetOrAdd(lang, l =>
    {
        var path = Path.Combine(_dir, $"{l}.json");
        return File.Exists(path) ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path)) ?? new() : new();
    });

    public string Get(string lang, string key)
    {
        if (For(lang).TryGetValue(key, out var v)) return v;
        if (For("en").TryGetValue(key, out v)) return v;
        if (For("ar").TryGetValue(key, out v)) return v;
        return key;
    }

    public static bool IsRtl(string lang) => lang is "ar" or "ur";
    public static string Normalize(string? lang) => Languages.Contains(lang) ? lang! : "ar";
}

/// <summary>The request's language: the X-Riflo-Lang header (the site's API calls), else the "lang" cookie, else the user's choice, else Arabic.</summary>
public class RequestText(IHttpContextAccessor http, Texts texts)
{
    public string Lang
    {
        get
        {
            var ctx = http.HttpContext;
            // the site's calls to its API carry the visitor's language in a header
            var header = ctx?.Request.Headers["X-Riflo-Lang"].FirstOrDefault();
            if (!string.IsNullOrEmpty(header)) return Texts.Normalize(header);
            var claim = ctx?.User.FindFirst("lang")?.Value;
            var cookie = ctx?.Request.Cookies["lang"];
            return Texts.Normalize(cookie ?? claim);
        }
    }

    public bool Rtl => Texts.IsRtl(Lang);
    public string this[string key] => texts.Get(Lang, key);
    public string F(string key, params object?[] args) => string.Format(CultureInfo.InvariantCulture, this[key], args);

    public static string Hm(int minutes)
    {
        minutes = ((minutes % 1440) + 1440) % 1440;
        return $"{minutes / 60:00}:{minutes % 60:00}";
    }

    public string Date(DateOnly d)
    {
        var culture = Lang switch { "ar" => "ar-SA", "ur" => "ur-PK", "id" => "id-ID", _ => "en-GB" };
        var c = CultureInfo.GetCultureInfo(culture);
        if (Lang == "ar") { c = (CultureInfo)c.Clone(); c.DateTimeFormat.Calendar = new GregorianCalendar(); }
        return d.ToDateTime(TimeOnly.MinValue).ToString("dddd d MMMM yyyy", c);
    }
}
