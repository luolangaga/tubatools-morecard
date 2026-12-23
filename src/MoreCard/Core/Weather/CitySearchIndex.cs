using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace MoreCard.Core.Weather;

internal static class CitySearchIndex
{
    internal const int MinimumQueryLength = 2;
    internal const int MaximumQueryLength = 80;
    private static readonly Lazy<City[]> Cities = new(Read);
    private sealed record City(WeatherPlace Place, string LocalLabel, string Main, string Local, string[] Aliases, long Population);

    internal static Task<IReadOnlyList<WeatherPlace>> FindAsync(string query, CancellationToken token) =>
        Task.Run<IReadOnlyList<WeatherPlace>>(() => Find(query, token), token);

    internal static bool IsHan(char c) => c is >= '\u3400' and <= '\u9fff' or >= '\uf900' and <= '\ufaff';

    internal static string Normalize(string text)
    {
        var key = new StringBuilder(text.Length);
        foreach (var c in text.Trim().Normalize(NormalizationForm.FormKD))
        {
            if (char.IsLetterOrDigit(c)) key.Append(char.ToLowerInvariant(c));
        }
        if (key.Length >= 3 && IsHan(key[0]) && key[^1] == '市') key.Length--;
        return key.ToString();
    }

    private static WeatherPlace[] Find(string query, CancellationToken token)
    {
        var key = Normalize(query);
        if (key.Length < MinimumQueryLength) return [];
        var isChinese = query.Any(IsHan);
        var matches = new List<(City City, int Rank)>();
        foreach (var city in Cities.Value)
        {
            token.ThrowIfCancellationRequested();
            var rank = city.Main == key || city.Local == key || Array.IndexOf(city.Aliases, key) >= 0 ? 0 :
                city.Main.StartsWith(key, StringComparison.Ordinal) || city.Local.StartsWith(key, StringComparison.Ordinal) ? 2 :
                key.Length >= 3 && city.Aliases.Any(a => a.StartsWith(key, StringComparison.Ordinal)) ? 3 : -1;
            if (rank >= 0) matches.Add((city, rank));
        }
        return matches.OrderBy(x => x.Rank).ThenByDescending(x => x.City.Population)
            .Select(x => isChinese && x.City.Local.Length != 0
                ? x.City.Place with { Name = x.City.LocalLabel }
                : x.City.Place)
            .DistinctBy(x => (x.Name, x.Region, Math.Round(x.Latitude, 2), Math.Round(x.Longitude, 2)))
            .Take(8).ToArray();
    }

    private static City[] Read()
    {
        using var resource = typeof(CitySearchIndex).Assembly.GetManifestResourceStream("MoreCard.GeoNamesSearch");
        if (resource is null) return [];
        using var compressed = new GZipStream(resource, CompressionMode.Decompress);
        using var reader = new StreamReader(compressed);
        var cities = new List<City>(35000);
        while (reader.ReadLine() is { } line)
        {
            var p = line.Split('\t');
            if (p.Length != 7 || !double.TryParse(p[0], CultureInfo.InvariantCulture, out var lat) ||
                !double.TryParse(p[1], CultureInfo.InvariantCulture, out var lon) ||
                !long.TryParse(p[5], CultureInfo.InvariantCulture, out var population))
                continue;
            var region = p[4] switch
            {
                "CN" => "中国", "HK" => "中国香港", "MO" => "中国澳门", "TW" => "中国台湾",
                "SG" => "新加坡", "JP" => "日本", "KR" => "韩国", "GB" => "英国",
                "US" => "美国", "FR" => "法国", "DE" => "德国", "CA" => "加拿大",
                "AU" => "澳大利亚", _ => RegionName(p[4])
            };
            var aliases = p[6].Split('|', StringSplitOptions.RemoveEmptyEntries).Select(Normalize)
                .Where(s => s.Length >= MinimumQueryLength).Distinct(StringComparer.Ordinal).ToArray();
            cities.Add(new(new(p[2], region, lat, lon), p[3],
                Normalize(p[2]), Normalize(p[3]), aliases, population));
        }
        return cities.ToArray();
    }

    private static string RegionName(string code)
    {
        try { return new RegionInfo(code).DisplayName; }
        catch (ArgumentException) { return code; }
    }
}
