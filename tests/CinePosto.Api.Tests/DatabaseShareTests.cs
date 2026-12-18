using CinePosto.Api;

namespace CinePosto.Api.Tests;

public sealed class DatabaseShareTests
{
    [Theory]
    [InlineData(null, 300)]
    [InlineData("", 300)]
    [InlineData("10", 10)]
    [InlineData("86400", 86400)]
    [InlineData("9", null)]
    [InlineData("86401", null)]
    [InlineData("-60", null)]
    [InlineData("5m", null)]
    public void TheCheckOfTheShare_IsAWholeNumberOfSeconds_From10ToADay(string? value, int? expected)
    {
        TimeSpan? interval = DatabaseShare.ReadCheckInterval(value, out string? error);

        Assert.Equal(expected is int seconds ? TimeSpan.FromSeconds(seconds) : null, interval);
        Assert.Equal(expected is null, error?.Contains(DatabaseShare.CheckSecondsKey, StringComparison.Ordinal) ?? false);
    }
}
