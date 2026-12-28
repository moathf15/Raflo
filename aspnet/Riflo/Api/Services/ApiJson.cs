using System.Text.Json;
using System.Text.Json.Serialization;

namespace Riflo.Api.Services;

/// <summary>
/// The one JSON format of the API: the API writes it and the site reads it back.
/// Fields are included (some page models use them), and a loop between linked rows is cut, not followed.
/// </summary>
public static class ApiJson
{
    public static readonly JsonSerializerOptions Options = Apply(new JsonSerializerOptions(JsonSerializerDefaults.Web));

    public static JsonSerializerOptions Apply(JsonSerializerOptions o)
    {
        o.IncludeFields = true;
        o.ReferenceHandler = ReferenceHandler.IgnoreCycles;
        o.PropertyNameCaseInsensitive = true;
        o.DefaultIgnoreCondition = JsonIgnoreCondition.Never;
        return o;
    }
}

/// <summary>The secret header that marks the site's own calls to its API (they are not rate limited twice).</summary>
public sealed class InternalCall(string key)
{
    public const string Header = "X-Riflo-Internal";
    public string Key { get; } = key;
    public bool Is(HttpRequest r) => r.Headers[Header] == Key;
}
