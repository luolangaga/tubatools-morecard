using System.Globalization;
using System.IO.Compression;
using System.Reflection;

namespace MoreCard.Core.Weather;

internal static class NearbyCity
{
    private static readonly Lazy<(string Name, double Lat, double Lon)[]> Cities = new(Read);

    internal static Task<string?> ResolveAsync(double latitude, double longitude) =>
        Task.Run(() => Resolve(latitude, longitude, Cities.Value));

    internal static string? Resolve(double latitude, double longitude, IEnumerable<(string Name, double Lat, double Lon)> cities)
    {
        string? nearest = null;
        var best = 60d;
        const double radians = Math.PI / 180;
        foreach (var (name, lat, lon) in cities)
        {
            if (Math.Abs(lat - latitude) > .55) continue;
            var dLat = (lat - latitude) * radians / 2;
            var dLon = (lon - longitude) * radians / 2;
            var a = Math.Pow(Math.Sin(dLat), 2) +
                    Math.Cos(latitude * radians) * Math.Cos(lat * radians) * Math.Pow(Math.Sin(dLon), 2);
            var distance = 12742 * Math.Asin(Math.Sqrt(Math.Clamp(a, 0, 1)));
            if (distance >= best) continue;
            nearest = name;
            best = distance;
        }
        return nearest;
    }

    private static (string, double, double)[] Read()
    {
        using var resource = typeof(NearbyCity).Assembly.GetManifestResourceStream("MoreCard.GeoNamesCities");
        if (resource is null) return [];
        using var packed = new GZipStream(resource, CompressionMode.Decompress);
        using var reader = new StreamReader(packed);
        var cities = new List<(string, double, double)>();
        while (reader.ReadLine() is { } line)
        {
            var parts = line.Split('\t');
            if (parts.Length == 3 && double.TryParse(parts[0], CultureInfo.InvariantCulture, out var lat)
                && double.TryParse(parts[1], CultureInfo.InvariantCulture, out var lon))
                cities.Add((parts[2], lat, lon));
        }
        return cities.ToArray();
    }
}
