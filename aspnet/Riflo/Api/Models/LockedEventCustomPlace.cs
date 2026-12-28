namespace Riflo.Api.Models;

public class LockedEventCustomPlace
{
    public int Id { get; set; }
    public int EventId { get; set; }
    public string Name { get; set; } = "";
    public double Lat { get; set; }
    public double Lng { get; set; }
}
