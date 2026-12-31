using Talabat.Domain.DomainServices.StuckOrders;
using Microsoft.Extensions.Configuration;
using Talabat.Application.AdminOrders;

namespace Talabat.Infrastructure.Tests.Configuration;

public sealed class StuckOrderLimitsTests
{
    [Fact]
    public void The_limits_default_to_the_specs()
    {
        var limits = Build().GetRequiredService<StuckOrderLimits>();

        Assert.Equal(
            (Minutes(30), Minutes(5), Minutes(15), Minutes(10), Minutes(45)),
            (limits.KitchenSlow, limits.NoAgent, limits.AgentNotArrived, limits.FoodNotPickedUp, limits.DropOffLate));
    }

    [Fact]
    public void Every_limit_binds_from_configuration()
    {
        var limits = Build(
                ("KitchenSlow", "00:31:00"),
                ("NoAgent", "00:06:00"),
                ("AgentNotArrived", "00:16:00"),
                ("FoodNotPickedUp", "00:11:00"),
                ("DropOffLate", "00:46:00"))
            .GetRequiredService<StuckOrderLimits>();

        Assert.Equal(
            (Minutes(31), Minutes(6), Minutes(16), Minutes(11), Minutes(46)),
            (limits.KitchenSlow, limits.NoAgent, limits.AgentNotArrived, limits.FoodNotPickedUp, limits.DropOffLate));
    }

    // A misconfigured limit must stop the host at startup, not fill the list with every order.
    [Theory]
    [InlineData("KitchenSlow", "00:00:00")]
    [InlineData("KitchenSlow", "-00:05:00")]
    [InlineData("NoAgent", "00:00:00")]
    [InlineData("NoAgent", "-00:05:00")]
    [InlineData("AgentNotArrived", "00:00:00")]
    [InlineData("AgentNotArrived", "-00:05:00")]
    [InlineData("FoodNotPickedUp", "00:00:00")]
    [InlineData("FoodNotPickedUp", "-00:05:00")]
    [InlineData("DropOffLate", "00:00:00")]
    [InlineData("DropOffLate", "-00:05:00")]
    public void A_non_positive_limit_is_rejected_at_startup(string name, string value)
    {
        var exception = Assert.Throws<InvalidOperationException>(() => Build((name, value)));

        Assert.Contains($"StuckOrders:{name}", exception.Message);
        Assert.Contains(TimeSpan.Parse(value).ToString(), exception.Message);
    }

    private static TimeSpan Minutes(int minutes) => TimeSpan.FromMinutes(minutes);

    private static ServiceProvider Build(params (string Name, string Value)[] limits)
    {
        var settings = limits.ToDictionary(limit => $"StuckOrders:{limit.Name}", limit => (string?)limit.Value);
        settings["ConnectionStrings:TalabatDb"] = "Server=(localdb)\\MSSQLLocalDB;Database=unused";

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        return new ServiceCollection().AddInfrastructure(configuration).BuildServiceProvider();
    }
}
