using NetTopologySuite.Geometries;
using static BloodLink.Api.Core.CoreEndpoints;

namespace BloodLink.Api.Core;

internal static class PakistanLocations
{
    internal sealed record Area(string Name, double Latitude, double Longitude);
    internal sealed record City(string Name, double Latitude, double Longitude, params Area[] Areas);

    internal static readonly City[] Cities =
    [
        new("Karachi", 24.8607, 67.0011, new("Stadium Road", 24.8920, 67.0735),
            new("Gulshan-e-Iqbal", 24.9245, 67.0870), new("Gulistan-e-Johar", 24.9206, 67.1300),
            new("Korangi", 24.8290, 67.1240), new("Clifton", 24.8179, 67.0297),
            new("DHA", 24.8055, 67.0573), new("Saddar", 24.8550, 67.0299),
            new("Karachi Cantonment", 24.8512, 67.0468), new("Civil Hospital", 24.8599, 67.0131),
            new("North Nazimabad", 24.9402, 67.0422), new("Malir", 24.8989, 67.1997)),
        new("Lahore", 31.5204, 74.3587, new("Johar Town", 31.4583, 74.2770),
            new("Anarkali", 31.5688, 74.3128), new("Gulberg", 31.5200, 74.3450),
            new("Model Town", 31.4821, 74.3243), new("DHA", 31.4729, 74.3907),
            new("Wapda Town", 31.4245, 74.2741), new("Shadman", 31.5391, 74.3301)),
        new("Islamabad", 33.6844, 73.0479, new("G-8", 33.7008, 73.0530),
            new("H-8", 33.6782, 73.0612), new("F-7", 33.7202, 73.0560),
            new("F-10", 33.6965, 73.0119), new("G-9", 33.6937, 73.0334), new("I-8", 33.6663, 73.0774)),
        new("Rawalpindi", 33.5651, 73.0169, new("Saddar", 33.5947, 73.0521),
            new("Satellite Town", 33.6460, 73.0660), new("Bahria Town", 33.5310, 73.1030)),
        new("Peshawar", 34.0151, 71.5249, new("Hayatabad", 33.9850, 71.4465),
            new("University Town", 34.0048, 71.4922), new("Saddar", 34.0062, 71.5521)),
        new("Faisalabad", 31.4504, 73.1350, new("People's Colony", 31.4032, 73.1061), new("Madina Town", 31.4153, 73.1231)),
        new("Multan", 30.1575, 71.5249, new("Cantt", 30.1919, 71.4462), new("Gulgasht Colony", 30.2219, 71.4773)),
        new("Hyderabad", 25.3960, 68.3578, new("Latifabad", 25.3662, 68.3495), new("Qasimabad", 25.4060, 68.3225)),
        new("Quetta", 30.1798, 66.9750, new("Jinnah Town", 30.2117, 66.9920), new("Satellite Town", 30.1800, 67.0272)),
        new("Gujranwala", 32.1877, 74.1945, new("Satellite Town", 32.1608, 74.1998), new("Model Town", 32.1718, 74.1826)),
        new("Sialkot", 32.4945, 74.5229, new("Cantt", 32.5155, 74.5453), new("Model Town", 32.5002, 74.5306)),
        new("Sukkur", 27.7244, 68.8228, new("Military Road", 27.7074, 68.8305), new("Rohri", 27.6815, 68.8997)),
        new("Bahawalpur", 29.3956, 71.6722, new("Model Town", 29.3993, 71.6661), new("Satellite Town", 29.3738, 71.7000))
    ];

    internal static Point? Resolve(string city, string area, double? latitude, double? longitude)
    {
        if (latitude is { } lat && longitude is { } lon && Coordinates(lat, lon))
            return PointAt(lat, lon);
        var entry = Cities.FirstOrDefault(item => Same(item.Name, city));
        if (entry is null)
            return null;
        var neighborhood = entry.Areas.FirstOrDefault(item => Same(item.Name, area));
        return neighborhood is null ? PointAt(entry.Latitude, entry.Longitude)
            : PointAt(neighborhood.Latitude, neighborhood.Longitude);
    }

    private static bool Same(string left, string right) =>
        string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
}
