using Infrastructure;
using Npgsql;
using Xunit;

namespace Api.Tests.Integration;

public sealed class PostgresPoolTests
{
    [Theory]
    [InlineData("", 16)]
    [InlineData("Maximum Pool Size=8", 8)]
    [InlineData("MaxPoolSize=32", 32)]
    [InlineData("MaxPoolSize=100", 100)]
    [InlineData("Minimum Pool Size=20", 20)]
    public void Default_pool_respects_explicit_bounds(string settings, int expected)
    {
        var value = ConfigureInfrastructureServices.ConfigurePool($"Host=localhost;Database=quiz;{settings}");
        var result = new NpgsqlConnectionStringBuilder(value);
        Assert.Equal(expected, result.MaxPoolSize);
        Assert.Equal("quiz", result.Database);
    }

    [Fact]
    public void Disabled_pool_stays_disabled()
    {
        var value = ConfigureInfrastructureServices.ConfigurePool("Host=localhost;Pooling=false");
        Assert.False(new NpgsqlConnectionStringBuilder(value).Pooling);
    }
}
