using System.Text.Json;
using System.Text.RegularExpressions;

namespace Riflo.Core.Content;

/// <summary>
/// Builds the Madinah catalogue from the RIFLO database file (v3.1, 20 Nov 2026), the translations and the sourced
/// additions. Nothing is invented; unknown stays unknown:
/// - visitable places only (attractions, museums, restaurants, cafés, viewpoints, walkways, parks, districts);
/// - places the earlier app had keep their ids;
/// - opening hours read per weekday (several periods a day, after midnight); Al-Baqi opens after Fajr (~3 h) and Asr (~1 h);
/// - published only when complete (summary, hours, cost, duration, inside the city); otherwise "review";
/// - places without usable coordinates are not imported (listed in the report).
/// </summary>
public static class MadinahImporter
{
    public sealed record Result(List<Place> Places, List<string> Report);

    private static readonly string[] Sections = { "Tourist_Attractions", "Museums", "Restaurants", "Cafes", "Viewpoints", "Walkways", "Parks", "Entertainment_Districts" };
    private static readonly Dictionary<string, string> ExistingId = new()
    {
        ["ChIJFUyNcqq_vRURL4656KnMyTk"] = "prophets-mosque", ["ChIJVamqs4S_vRURTvpFL0MLx2g"] = "quba", ["ChIJuVCjmde-vRURPporyViUQdo"] = "qiblatayn",
        ["ChIJ84efc-K-vRUR2h2Z_b1UFOQ"] = "seven-mosques", ["ChIJJSqqWAa_vRURViqW1ezAeok"] = "ghamama", ["ChIJNV83dX2-vRUR2ohgbOv73t4"] = "uhud",
        ["ChIJgX6_Ds6VvRURExnN5yAcx4w"] = "dar-almadinah", ["ChIJ_QuguQ-_vRUR9kJrZN4oXDg"] = "hejaz-railway", ["ChIJqY3lrSe_vRURXEHsdVdrqDA"] = "quba-walk"
    };
    private const string Baqi = "ChIJAUtLZ4K_vRURQtTcuxAVRCw";
    private static readonly HashSet<string> SacredIds = new() { "ChIJNV83dX2-vRUR2ohgbOv73t4", Baqi };
    /// <summary>Access notes that only repeat the opening hours: not visiting notes.</summary>
    private static readonly HashSet<string> AccessIsHours = new() { "ChIJ4xAm0Vq_vRURqd3GFYzY2fg", "ChIJGT11g4S_vRURxpYoelAcA2w", "ChIJERFzTMS-vRURzKNIJMxziDs", "ChIJicL5gYzAvRURvNvIj0HuMjw", "ChIJMao10YC_vRURBshrbGLIUvk" };
    private static readonly string[] Langs = { "ar", "en", "ur", "id" };
    private static readonly Dictionary<string, string> MosqueEtiquette = new()
    {
        ["ar"] = "احتشام في اللباس، وخفض الصوت، واحترام أوقات الصلاة والمصلين.",
        ["en"] = "Modest dress, a low voice, and respect for prayer times and worshippers.",
        ["ur"] = "باوقار لباس، دھیمی آواز، اور نماز کے اوقات و نمازیوں کا احترام۔",
        ["id"] = "Berpakaian sopan, merendahkan suara, serta menghormati waktu salat dan jamaah."
    };
    /// <summary>Al-Baqi: after Fajr about 3 hours, after Asr about 1 hour (unofficial sources; the founder is confirming).</summary>
    private static readonly Dictionary<string, string> BaqiHours = new()
    {
        ["ar"] = "يوميًا بعد صلاة الفجر (نحو 3 ساعات) وبعد صلاة العصر (نحو ساعة). الدخول للرجال، والمواعيد تتغير في المواسم.",
        ["en"] = "Daily after Fajr prayer (about 3 hours) and after Asr prayer (about 1 hour). Entry for men; times change in the seasons.",
        ["ur"] = "روزانہ نمازِ فجر کے بعد (تقریباً 3 گھنٹے) اور نمازِ عصر کے بعد (تقریباً ایک گھنٹہ)۔ داخلہ مردوں کے لیے؛ اوقات موسم کے ساتھ بدلتے ہیں۔",
        ["id"] = "Setiap hari setelah salat Subuh (sekitar 3 jam) dan setelah salat Asar (sekitar 1 jam). Masuk untuk laki-laki; jam berubah sesuai musim."
    };
    public const double MaxKmFromCity = 60;

    public static Result Import(string databaseJsonPath, string translationsJsonPath, string additionsJsonPath)
    {
        using var db = JsonDocument.Parse(File.ReadAllText(databaseJsonPath));
        using var tr = JsonDocument.Parse(File.ReadAllText(translationsJsonPath));
        using var add = JsonDocument.Parse(File.ReadAllText(additionsJsonPath));
        var city = new LatLng(24.4672, 39.6112);
        var places = new List<Place>();
        var report = new List<string>();
        var skipped = new List<string>();
        var used = new HashSet<string>();
        var data = db.RootElement.GetProperty("data");

        foreach (var section in Sections)
        {
            foreach (var r in data.GetProperty(section).EnumerateArray())
            {
                string placeId = Str(r, "Place_ID")!, nameAr = Str(r, "Name_AR")!, nameEn = Str(r, "Name_EN") ?? nameAr;
                string id = ExistingId.TryGetValue(placeId, out var known) ? known : Slug(nameEn);
                if (!used.Add(id)) throw new InvalidOperationException($"duplicate id {id}");
                double? lat = Num(r, "Latitude"), lng = Num(r, "Longitude");
                string coordStatus = Str(r, "Coord_Status") ?? "";
                if (lat is null || lng is null || Regex.IsMatch(coordStatus, "not_verified|do_not_navigate", RegexOptions.IgnoreCase))
                {
                    skipped.Add($"skipped {id,-48} no usable coordinates ({coordStatus}) — {nameAr}");
                    continue;
                }
                string category = CategoryOf(section, Str(r, "Sub_Category") ?? "", placeId);
                var parsed = HoursParser.Parse(Str(r, "Opening_Hours"));
                OpeningHours? hours = parsed is null ? null : HoursParser.PlannerHours(parsed);
                if (placeId == Baqi && hours is not null)
                    hours = new OpeningHours { Open = hours.Open, Close = hours.Close, PrayerWindows = new[] { new PrayerWindow(PrayerName.Fajr, 180), new PrayerWindow(PrayerName.Asr, 60) } };
                bool free = r.TryGetProperty("Is_Free_Entry", out var f) && f.ValueKind == JsonValueKind.True;
                decimal? entry = (decimal?)Num(r, "Entry_Fee_Adult");
                decimal? cost = category == Categories.Food ? (decimal?)Num(r, "Avg_Cost_Per_Person") : entry ?? (free ? 0 : null);
                bool sacred = SacredIds.Contains(placeId);
                bool mosqueLike = (category == Categories.Religious && !sacred) || id is "seven-mosques" or "ghamama";
                string? access = AccessIsHours.Contains(placeId) ? null : Str(r, "Access_Restrictions");
                string? Notes(string lang, string? accessText) => mosqueLike ? string.Join(" ", new[] { MosqueEtiquette[lang], accessText }.Where(s => !string.IsNullOrWhiteSpace(s))) : accessText;
                string? official = Host(Str(r, "Official_Website"));
                bool viaMaps = Regex.IsMatch(Str(r, "Verification_Status") ?? "", "maps", RegexOptions.IgnoreCase) || Regex.IsMatch(Str(r, "Price_Source_Name") ?? "", "google maps", RegexOptions.IgnoreCase);
                string source = string.Join("، ", new[] { official is not null && !official.Contains("google.") ? official : null, viaMaps || official is null ? "Google Maps" : null }.Where(s => s is not null));
                var translations = new Dictionary<string, PlaceText>();
                tr.RootElement.TryGetProperty(placeId, out var trEl);
                foreach (var lang in Langs.Skip(1))
                {
                    JsonElement t = default;
                    bool has = trEl.ValueKind == JsonValueKind.Object && trEl.TryGetProperty(lang, out t);
                    string? name = has ? Str(t, "name") : null;
                    if (lang == "en" && name is null) name = nameEn;
                    string? accessText = has ? Str(t, "access") : null;
                    string? notes = access is not null ? Notes(lang, accessText) : mosqueLike ? MosqueEtiquette[lang] : null;
                    string? hoursText = parsed is null ? null : placeId == Baqi ? BaqiHours[lang] : HoursParser.Text(parsed, lang);
                    translations[lang] = new PlaceText(name, has ? Str(t, "summary") : null, notes, hoursText);
                }
                var verified = Str(r, "Last_Verified_Date");
                var place = new Place
                {
                    Id = id, Name = nameAr, Summary = Str(r, "Description") ?? "", Category = category, Location = new LatLng(lat.Value, lng.Value),
                    VisitMinutes = (int)(Num(r, "Estimated_Duration_Min") ?? 0), CostPerPerson = cost,
                    OpeningHoursText = parsed is null ? null : placeId == Baqi ? BaqiHours["ar"] : HoursParser.Text(parsed, "ar"),
                    Hours = hours, Source = source, VerifiedAt = verified is null ? null : DateOnly.Parse(verified), BestTime = BestTimeOf(Str(r, "Best_Time_To_Visit")),
                    Etiquette = Notes("ar", access), Sacred = sacred, GooglePlaceId = placeId.StartsWith("ChIJ") ? placeId : null, Translations = translations, Status = "published"
                };
                var problems = PublishProblems(place, city);
                if (Regex.IsMatch($"{Str(r, "Cost_Type")} {Str(r, "Opening_Hours")}", "under_development|maintenance", RegexOptions.IgnoreCase) || (Str(r, "Opening_Hours") ?? "").Contains("صيانة")) problems.Add("under maintenance");
                if (problems.Count > 0) { place = Clone(place, "review"); report.Add($"review  {id,-48} {string.Join(", ", problems)}"); }
                places.Add(place);
            }
        }
        foreach (var a in add.RootElement.GetProperty("places").EnumerateArray())
        {
            string id = Str(a, "id")!;
            if (!used.Add(id)) throw new InvalidOperationException($"duplicate id {id}");
            var translations = new Dictionary<string, PlaceText>();
            foreach (var lang in Langs.Skip(1))
            {
                var t = a.GetProperty("translations").GetProperty(lang);
                translations[lang] = new PlaceText(Str(t, "name"), Str(t, "summary"), MosqueEtiquette[lang]);
            }
            var place = new Place
            {
                Id = id, Name = Str(a, "name")!, Summary = Str(a, "summary")!, Category = Str(a, "category")!, Location = new LatLng(Num(a, "lat")!.Value, Num(a, "lng")!.Value),
                VisitMinutes = (int)Num(a, "visitMinutes")!.Value, CostPerPerson = (decimal?)Num(a, "costPerPerson"), Source = Str(a, "source"), VerifiedAt = DateOnly.Parse(Str(a, "verifiedAt")!),
                Etiquette = MosqueEtiquette["ar"], Status = "review", Translations = translations
            };
            places.Add(place);
            report.Add($"review  {id,-48} {string.Join(", ", PublishProblems(place, city))} (added: {place.Source})");
        }
        report.Insert(0, $"{places.Count} places: {places.Count(p => p.Status == "published")} published");
        report.AddRange(skipped);
        return new Result(places, report);
    }

    /// <summary>What a place lacks before it can be published.</summary>
    public static List<string> PublishProblems(Place p, LatLng city)
    {
        var o = new List<string>();
        if (string.IsNullOrWhiteSpace(p.Summary)) o.Add("summary");
        if (p.Hours is null) o.Add("hours");
        if (p.CostPerPerson is null) o.Add("cost");
        if (p.VisitMinutes <= 0) o.Add("duration");
        if (Geo.DistanceKm(city, p.Location) > MaxKmFromCity) o.Add("location");
        return o;
    }

    private static Place Clone(Place p, string status) => new()
    {
        Id = p.Id, CityId = p.CityId, Name = p.Name, Summary = p.Summary, Category = p.Category, Location = p.Location, VisitMinutes = Math.Max(5, p.VisitMinutes),
        CostPerPerson = p.CostPerPerson, OpeningHoursText = p.OpeningHoursText, Hours = p.Hours, Source = p.Source, VerifiedAt = p.VerifiedAt, BestTime = p.BestTime,
        Etiquette = p.Etiquette, Status = status, Sacred = p.Sacred, GooglePlaceId = p.GooglePlaceId, Translations = p.Translations
    };

    private static string CategoryOf(string section, string sub, string placeId) => section switch
    {
        "Museums" => Categories.Museum,
        "Restaurants" or "Cafes" or "Entertainment_Districts" => Categories.Food,
        "Viewpoints" or "Walkways" or "Parks" => Categories.Nature,
        _ => ExistingId.GetValueOrDefault(placeId) is "seven-mosques" or "uhud" ? Categories.History
            : sub.Contains("Mosque", StringComparison.OrdinalIgnoreCase) || SacredIds.Contains(placeId) ? Categories.Religious : Categories.History
    };

    private static string BestTimeOf(string? text)
    {
        if (text is null) return "any";
        var t = text.ToLowerInvariant();
        var kinds = new HashSet<string>();
        if (Regex.IsMatch(t, "morning|fajr|breakfast")) kinds.Add("morning");
        if (Regex.IsMatch(t, "afternoon|lunch|midday|asr")) kinds.Add("afternoon");
        if (Regex.IsMatch(t, "evening|night|dinner|isha|sunset")) kinds.Add("evening");
        return kinds.Count == 1 ? kinds.First() : "any";
    }

    private static string Slug(string s)
    {
        var x = Regex.Replace(s.ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormKD), @"[^\w\s-]", "");
        x = Regex.Replace(x, @"[\s_]+", "-");
        x = Regex.Replace(x, "-+", "-").Trim('-');
        return x.Length > 60 ? x[..60] : x;
    }

    private static string? Host(string? url)
    {
        if (url is null || !Uri.TryCreate(url, UriKind.Absolute, out var u)) return null;
        return u.Host.StartsWith("www.") ? u.Host[4..] : u.Host;
    }

    private static string? Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString()) ? v.GetString()!.Trim() : null;
    private static double? Num(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
}

/// <summary>Opening-hours text of the database file → per-weekday periods, the planner's hours, and text in four languages.</summary>
public static class HoursParser
{
    /// <summary>A period: open and close in minutes (close capped at midnight for planning) and the closing time as written.</summary>
    public sealed record Period(int Open, int Close, string Written);
    public sealed record Parsed(List<Period>[] ByDay);

    private static readonly string[] Days = { "Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat" };
    private static string Hhmm(int m) => m >= 1440 ? "24:00" : $"{m / 60:00}:{m % 60:00}";

    private static List<int>? ParseDays(string spec)
    {
        var s = spec.Trim();
        if (Regex.IsMatch(s, "^(daily|every ?day)$", RegexOptions.IgnoreCase)) return Enumerable.Range(0, 7).ToList();
        var outSet = new List<int>();
        foreach (var part in s.Split('/', ','))
        {
            var m = Regex.Match(part.Trim(), @"^([A-Z][a-z]{2})[a-z]*(?:\s*-\s*([A-Z][a-z]{2})[a-z]*)?$");
            if (!m.Success) return null;
            int a = Array.IndexOf(Days, m.Groups[1].Value), b = m.Groups[2].Success ? Array.IndexOf(Days, m.Groups[2].Value) : a;
            if (a < 0 || b < 0) return null;
            for (int d = a; ; d = (d + 1) % 7) { if (!outSet.Contains(d)) outSet.Add(d); if (d == b) break; }
        }
        return outSet;
    }

    public static Parsed? Parse(string? text)
    {
        if (text is null || !Regex.IsMatch(text, @"\d{1,2}:\d{2}")) return null;
        var byDay = Enumerable.Range(0, 7).Select(_ => new List<Period>()).ToArray();
        var mentioned = new HashSet<int>();
        foreach (var raw in text.Split(';'))
        {
            var chunk = raw.Trim();
            var m = Regex.Match(chunk, @"^([A-Za-z/ ,-]+?):\s*(.*)$");
            var days = m.Success ? ParseDays(m.Groups[1].Value) : Enumerable.Range(0, 7).ToList();
            var body = m.Success ? m.Groups[2].Value : chunk;
            if (days is null) return null;
            foreach (var d in days) mentioned.Add(d);
            if (Regex.IsMatch(body, "closed", RegexOptions.IgnoreCase) && !Regex.IsMatch(body, @"\d{1,2}:\d{2}")) continue;
            if (Regex.IsMatch(body, @"\b24\s*h(ours)?\b", RegexOptions.IgnoreCase) && !Regex.IsMatch(body, @"\d{1,2}:\d{2}"))
            {
                foreach (var d in days) byDay[d].Add(new Period(0, 1440, "24:00"));
                continue;
            }
            foreach (Match r in Regex.Matches(body, @"(\d{1,2}):(\d{2})\s*-\s*(\d{1,2}):(\d{2})"))
            {
                int open = int.Parse(r.Groups[1].Value) * 60 + int.Parse(r.Groups[2].Value);
                int closeRaw = int.Parse(r.Groups[3].Value) * 60 + int.Parse(r.Groups[4].Value);
                int close = closeRaw == 23 * 60 + 59 ? 1440 : closeRaw;
                if (close <= open) close = 1440;
                string written = close == 1440 && closeRaw != 23 * 60 + 59 ? $"{r.Groups[3].Value.PadLeft(2, '0')}:{r.Groups[4].Value}" : Hhmm(close);
                foreach (var d in days) byDay[d].Add(new Period(open, close, written));
            }
        }
        if (!byDay.Any(p => p.Count > 0)) return null;
        if (mentioned.Count < 7 && !Regex.IsMatch(text, "closed", RegexOptions.IgnoreCase)) return null;
        return new Parsed(byDay);
    }

    /// <summary>Per weekday the longest period; the usual window is the most common one; per-day list only when they differ.</summary>
    public static OpeningHours? PlannerHours(Parsed p)
    {
        var days = p.ByDay.Select(periods => periods.OrderByDescending(x => x.Close - x.Open).Select(x => ((int, int)?)(x.Open, x.Close)).FirstOrDefault()).ToArray();
        var open = days.Where(d => d is not null).Select(d => d!.Value).ToList();
        if (open.Count == 0) return null;
        var usual = open.GroupBy(x => x).OrderByDescending(g => g.Count()).First().Key;
        var closedOn = days.Select((d, i) => d is null ? i : -1).Where(i => i >= 0).ToArray();
        bool varies = open.Any(d => d != usual) || p.ByDay.Any(x => x.Count > 1);
        return new OpeningHours { Open = usual.Item1, Close = usual.Item2, ClosedOn = closedOn, Days = varies ? days : null };
    }

    private static readonly Dictionary<string, string[]> DayNames = new()
    {
        ["ar"] = new[] { "الأحد", "الاثنين", "الثلاثاء", "الأربعاء", "الخميس", "الجمعة", "السبت" },
        ["en"] = new[] { "Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat" },
        ["ur"] = new[] { "اتوار", "پیر", "منگل", "بدھ", "جمعرات", "جمعہ", "ہفتہ" },
        ["id"] = new[] { "Min", "Sen", "Sel", "Rab", "Kam", "Jum", "Sab" }
    };
    private static readonly Dictionary<string, (string Daily, string AllDay, string Closed, string Sep)> Words = new()
    {
        ["ar"] = ("يوميًا", "مفتوح طوال اليوم", "مغلق", "، "),
        ["en"] = ("Daily", "Open all day", "closed", ", "),
        ["ur"] = ("روزانہ", "پورا دن کھلا", "بند", "، "),
        ["id"] = ("Setiap hari", "Buka sepanjang hari", "tutup", ", ")
    };

    /// <summary>Readable hours in a language, Saturday first, days with the same hours grouped.</summary>
    public static string Text(Parsed p, string lang)
    {
        var w = Words[lang];
        string Label(List<Period> ps) => ps.Count == 1 && ps[0].Open == 0 && ps[0].Close == 1440 ? w.AllDay : string.Join(w.Sep, ps.Select(x => $"{Hhmm(x.Open)}–{x.Written}"));
        var order = new[] { 6, 0, 1, 2, 3, 4, 5 };
        var groups = new List<(List<int> Days, string Text)>();
        foreach (var d in order)
        {
            var t = p.ByDay[d].Count > 0 ? Label(p.ByDay[d]) : w.Closed;
            if (groups.Count > 0 && groups[^1].Text == t) groups[^1].Days.Add(d); else groups.Add((new List<int> { d }, t));
        }
        if (groups.Count == 1) return groups[0].Text == w.AllDay ? w.AllDay : $"{w.Daily} {groups[0].Text}";
        var names = DayNames[lang];
        return string.Join(lang is "en" or "id" ? "; " : "؛ ", groups.Select(g => $"{(g.Days.Count > 1 ? $"{names[g.Days[0]]}–{names[g.Days[^1]]}" : names[g.Days[0]])}: {g.Text}"));
    }
}
