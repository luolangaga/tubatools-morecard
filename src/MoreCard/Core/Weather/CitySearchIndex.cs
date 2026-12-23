using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace MoreCard.Core.Weather;

internal static class CitySearchIndex
{
    internal const int MinimumQueryLength = 2;
    internal const int MaximumQueryLength = 80;
    // Build lazily off the UI thread. Each bucket preserves the catalog's original
    // ordering, so stable ties, local names and the exact/prefix ranking are unchanged.
    private static readonly Lazy<Dictionary<char,List<City>>> Buckets = new(Read);
    private static readonly Dictionary<(string Key,bool Chinese),WeatherPlace[]> Recent=new();
    private static readonly Queue<(string Key,bool Chinese)> RecentOrder=new();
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
        token.ThrowIfCancellationRequested();
        var lookup=(key,isChinese);
        lock(Recent)if(Recent.TryGetValue(lookup,out var old))return old;
        if(!Buckets.Value.TryGetValue(key[0],out var candidates))return [];
        var matches = new List<(City City, int Rank)>();
        foreach (var city in candidates)
        {
            token.ThrowIfCancellationRequested();
            var rank = city.Main == key || city.Local == key || Array.IndexOf(city.Aliases, key) >= 0 ? 0 :
                city.Main.StartsWith(key, StringComparison.Ordinal) || city.Local.StartsWith(key, StringComparison.Ordinal) ? 2 :
                key.Length >= 3 && AliasPrefix(city.Aliases,key) ? 3 : -1;
            if (rank >= 0) matches.Add((city, rank));
        }
        var result = matches.OrderBy(x => x.Rank).ThenByDescending(x => x.City.Population)
            .Select(x => isChinese && x.City.Local.Length != 0
                ? x.City.Place with { Name = x.City.LocalLabel }
                : x.City.Place)
            .DistinctBy(x => (x.Name, x.Region, Math.Round(x.Latitude, 2), Math.Round(x.Longitude, 2)))
            .Take(8).ToArray();
        token.ThrowIfCancellationRequested();
        lock(Recent){
            if(!Recent.ContainsKey(lookup)){
                if(Recent.Count>=32)Recent.Remove(RecentOrder.Dequeue());
                Recent[lookup]=result;RecentOrder.Enqueue(lookup);
            }
        }
        return result;
    }

    private static bool AliasPrefix(string[] aliases,string key){
        foreach(var name in aliases)if(name.StartsWith(key,StringComparison.Ordinal))return true;
        return false;
    }
    private static Dictionary<char,List<City>> Read()
    {
        using var resource = typeof(CitySearchIndex).Assembly.GetManifestResourceStream("MoreCard.GeoNamesSearch");
        if (resource is null) return [];
        using var compressed = new GZipStream(resource, CompressionMode.Decompress);
        using var reader = new StreamReader(compressed);
        var buckets=new Dictionary<char,List<City>>();
        var heads=new HashSet<char>();var regions=new Dictionary<string,string>(StringComparer.Ordinal);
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
                "AU" => "澳大利亚", _ => regions.TryGetValue(p[4],out var known)?known:(regions[p[4]]=RegionName(p[4]))
            };
            var aliases = p[6].Split('|', StringSplitOptions.RemoveEmptyEntries).Select(Normalize)
                .Where(s => s.Length >= MinimumQueryLength).Distinct(StringComparer.Ordinal).ToArray();
            var city=new City(new(p[2], region, lat, lon), p[3],Normalize(p[2]),Normalize(p[3]),aliases,population);
            heads.Clear();if(city.Main.Length>0)heads.Add(city.Main[0]);if(city.Local.Length>0)heads.Add(city.Local[0]);
            foreach(var name in aliases)if(name.Length>0)heads.Add(name[0]);
            foreach(char initial in heads){if(!buckets.TryGetValue(initial,out var bucket))buckets[initial]=bucket=new();bucket.Add(city);}
        }
        return buckets;
    }

    private static string RegionName(string code)
    {
        try { return new RegionInfo(code).DisplayName; }
        catch (ArgumentException) { return code; }
    }
}
