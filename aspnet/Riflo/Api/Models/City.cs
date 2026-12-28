namespace Riflo.Api.Models;

public class City
{
    public string Id { get; set; } = "";
    public string NameAr { get; set; } = "";
    public double Lat { get; set; }
    public double Lng { get; set; }
    public string TimeZone { get; set; } = "Asia/Riyadh";
    public bool Active { get; set; } = true;
}
