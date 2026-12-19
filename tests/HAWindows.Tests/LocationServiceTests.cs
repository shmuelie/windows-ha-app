using HAWindows.Services;
using Xunit;

namespace HAWindows.Tests;

public class LocationServiceTests
{
    [Theory]
    [InlineData(null, null)]
    [InlineData(double.NaN, null)]
    [InlineData(double.PositiveInfinity, null)]
    [InlineData(double.NegativeInfinity, null)]
    [InlineData(3e12, null)]
    [InlineData(-3e12, null)]
    [InlineData(0.0, 0)]
    [InlineData(12.4, 12)]
    [InlineData(12.6, 13)]
    [InlineData(-42.7, -43)]
    public void SafeToInt_HandlesNonFiniteOverflowAndRounding(double? input, int? expected)
    {
        Assert.Equal(expected, LocationService.SafeToInt(input));
    }

    [Fact]
    public async Task SendSingleLocationAsync_NotRegistered_ReturnsFalseWithoutCallingWebhook()
    {
        using var scope = new TempSettingsScope();
        using var handler = new MockHttpMessageHandler((_, _, _) =>
            throw new InvalidOperationException("Should not be called when not registered"));
        using var tokenSvc = new TokenService(scope.Settings, handler);
        using var api = new HaApiService(scope.Settings, tokenSvc, handler);
        var webhook = new WebhookService(scope.Settings, api);
        var location = new LocationService(webhook, scope.Settings);

        var ok = await location.SendSingleLocationAsync();

        Assert.False(ok);
        Assert.Empty(handler.Requests);
    }
}
