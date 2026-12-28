namespace Riflo.Api.Models;

public class PlaceTranslationRow
{
    public string PlaceId { get; set; } = "";
    public string Lang { get; set; } = "";
    public string? Name { get; set; }
    public string? Summary { get; set; }
    public string? Etiquette { get; set; }
    public string? OpeningHours { get; set; }
}
