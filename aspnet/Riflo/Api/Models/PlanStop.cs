namespace Riflo.Api.Models;

public class PlanStop
{
    public int PlanId { get; set; }
    public int DayIndex { get; set; }
    public int Position { get; set; }
    public string PlaceId { get; set; } = "";
}
