using System.Net;
using System.Globalization;
using MoreCard.Core.Weather;

namespace MoreCard.Core.Tests;

public sealed class WeatherServiceTests
{
    [Fact]
    public async Task SearchTrimsAndEncodesOnlyTheChosenCity()
    {
        using var handler = new Stub("""{"results":[{"name":"成都","admin1":"四川","country":"中国","latitude":30.67,"longitude":104.06}]}""");
        using var client = new HttpClient(handler);
        var result = Assert.Single(await new WeatherService(client).FindAsync(" 示例城 ", default));
        Assert.Equal("成都 · 四川 / 中国", result.DisplayName);
        Assert.Equal("geocoding-api.open-meteo.com", handler.Uri!.Host);
        Assert.Contains("name=%E7%A4%BA%E4%BE%8B%E5%9F%8E", handler.Uri.Query);
    }

    [Fact]
    public async Task EmptyResultsAndOneCharacterDoNotInventAPlace()
    {
        using var handler = new Stub("{}");
        using var client = new HttpClient(handler);
        var service = new WeatherService(client);
        Assert.Empty(await service.FindAsync("雨", default));
        Assert.Null(handler.Uri);
        Assert.Empty(await service.FindAsync("Notacity", default));
    }

    [Fact]
    public async Task ForecastUsesInvariantCoordinatesAndActualWeatherCode()
    {
        using var handler = new Stub("""{"current":{"temperature_2m":21.3,"apparent_temperature":19.2,"weather_code":95,"is_day":0,"wind_speed_10m":22.1}}""");
        using var client = new HttpClient(handler);
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            var result = await new WeatherService(client).GetAsync(new("Example", "", 10.5, -20.25), default);
            Assert.Equal(21.3, result.Temperature);
            Assert.Equal("雷雨", result.Description);
            Assert.False(result.Day);
            Assert.Contains("latitude=10.500&longitude=-20.250", handler.Uri!.Query);
        }
        finally { CultureInfo.CurrentCulture = before; }
    }

    [Theory]
    [InlineData("北京市", "北京", 39.9, 116.4)]
    [InlineData("上海", "上海", 31.2, 121.5)]
    [InlineData("成都市", "成都", 30.7, 104.1)]
    [InlineData("深圳市", "深圳", 22.5, 114.1)]
    [InlineData("廣州市", "广州", 23.1, 113.3)]
    [InlineData("  bei jing ", "Beijing", 39.9, 116.4)]
    [InlineData("Chengdu", "Chengdu", 30.7, 104.1)]
    [InlineData("Singapore", "Singapore", 1.3, 103.9)]
    [InlineData("東京", "东京", 35.7, 139.7)]
    public async Task OfflineCitySearchDoesNotNeedTheNetwork(string query, string name, double lat, double lon)
    {
        using var handler = new Stub("invalid");
        using var client = new HttpClient(handler);
        var result = await new WeatherService(client).FindAsync(query, default);
        Assert.NotEmpty(result);
        var top = result.First();
        Assert.Equal(name, top.Name);
        Assert.InRange(top.Latitude, lat - .3, lat + .3);
        Assert.InRange(top.Longitude, lon - .3, lon + .3);
        Assert.Null(handler.Uri);
    }

    private sealed class Stub(string payload) : HttpMessageHandler
    {
        public Uri? Uri { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Uri = request.RequestUri;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(payload) });
        }
    }
}
