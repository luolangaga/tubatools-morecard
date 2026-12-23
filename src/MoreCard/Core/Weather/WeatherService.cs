using System.Globalization;
using System.Text.Json;

namespace MoreCard.Core.Weather;

public sealed record WeatherPlace(string Name, string Region, double Latitude, double Longitude)
{
    public string DisplayName => string.IsNullOrWhiteSpace(Region) || Region == Name ? Name : $"{Name} · {Region}";
}
public sealed record WeatherReading(double Temperature, double FeelsLike, int Code, bool Day, double Wind)
{
    public string Description => Code switch
    {
        0 => Day ? "晴朗" : "晴夜", 1 or 2 => "少云", 3 => "阴", 45 or 48 => "雾",
        >= 51 and <= 57 => "毛毛雨", >= 61 and <= 67 or >= 80 and <= 82 => "有雨",
        >= 71 and <= 77 or 85 or 86 => "有雪", >= 95 and <= 99 => "雷雨", _ => "天气未知"
    };
}

public sealed class WeatherService(HttpClient http)
{
    public async Task<IReadOnlyList<WeatherPlace>> FindAsync(string city, CancellationToken ct)
    {
        city = city.Trim();
        if (city.Length is < CitySearchIndex.MinimumQueryLength or > CitySearchIndex.MaximumQueryLength) return [];
        if (CitySearchIndex.Normalize(city).Length < CitySearchIndex.MinimumQueryLength) return [];
        var local = await CitySearchIndex.FindAsync(city, ct);
        if (local.Count > 0) return local;
        var url = $"https://geocoding-api.open-meteo.com/v1/search?name={Uri.EscapeDataString(city)}&count=5&language=zh&format=json";
        using var stream = await http.GetStreamAsync(url, ct);
        using var json = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        if (!json.RootElement.TryGetProperty("results", out var results)) return [];
        return results.EnumerateArray().Select(x => new WeatherPlace(
            x.GetProperty("name").GetString() ?? city,
            string.Join(" / ", new[] { Read(x, "admin1"), Read(x, "country") }.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct()),
            x.GetProperty("latitude").GetDouble(), x.GetProperty("longitude").GetDouble())).ToArray();
    }

    private static string? Read(JsonElement x, string name) => x.TryGetProperty(name, out var p) ? p.GetString() : null;

    public async Task<WeatherReading> GetAsync(WeatherPlace place, CancellationToken ct)
    {
        var lat = place.Latitude.ToString("F3", CultureInfo.InvariantCulture);
        var lon = place.Longitude.ToString("F3", CultureInfo.InvariantCulture);
        var url = $"https://api.open-meteo.com/v1/forecast?latitude={lat}&longitude={lon}&current=temperature_2m,apparent_temperature,is_day,weather_code,wind_speed_10m";
        using var stream = await http.GetStreamAsync(url, ct);
        using var json = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        var x = json.RootElement.GetProperty("current");
        return new WeatherReading(x.GetProperty("temperature_2m").GetDouble(),
            x.GetProperty("apparent_temperature").GetDouble(), x.GetProperty("weather_code").GetInt32(),
            x.GetProperty("is_day").GetInt32() == 1, x.GetProperty("wind_speed_10m").GetDouble());
    }
}
