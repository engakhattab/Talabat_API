using Talabat.Domain.Aggregates.Users;

namespace Talabat.Domain.Tests;

/// <summary>
/// P8-T1, spec 014, "What counts as capacity": all of a Busy period, and an Available one from its start to the last
/// time the agent was seen.
/// </summary>
public class AvailabilityPeriodTests
{
    private const int AgentId = 7;

    [Fact]
    public void An_available_period_counts_until_the_agent_was_last_seen()
    {
        var period = Period(DeliveryAgentStatus.Available, At("18:00"), lastSeenAt: At("18:40"), endedAt: At("19:00"));

        Assert.Equal(TimeSpan.FromMinutes(40), period.GetCountedTime(At("00:00"), At("23:00")));
    }

    [Fact]
    public void An_open_available_period_counts_until_the_agent_was_last_seen_and_not_until_now()
    {
        var period = Period(DeliveryAgentStatus.Available, At("18:00"), lastSeenAt: At("18:40"));

        Assert.Equal(TimeSpan.FromMinutes(40), period.GetCountedTime(At("00:00"), At("23:00")));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("19:00")]
    public void An_available_period_in_which_the_agent_was_never_seen_counts_for_nothing(string? endedAt)
    {
        var period = Period(DeliveryAgentStatus.Available, At("18:00"), endedAt: endedAt is null ? null : At(endedAt));

        Assert.Equal(TimeSpan.Zero, period.GetCountedTime(At("00:00"), At("23:00")));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("18:05")]
    public void A_busy_period_counts_whole_however_long_the_agent_was_not_seen(string? lastSeenAt)
    {
        var period = Period(
            DeliveryAgentStatus.Busy,
            At("18:00"),
            lastSeenAt is null ? null : At(lastSeenAt),
            endedAt: At("19:00"));

        Assert.Equal(TimeSpan.FromMinutes(60), period.GetCountedTime(At("00:00"), At("23:00")));
    }

    [Fact]
    public void An_open_busy_period_counts_until_the_end_of_the_time_asked_for()
    {
        var period = Period(DeliveryAgentStatus.Busy, At("18:00"), lastSeenAt: At("18:05"));

        Assert.Equal(TimeSpan.FromMinutes(75), period.GetCountedTime(At("00:00"), At("19:15")));
    }

    [Theory]
    [InlineData(DeliveryAgentStatus.Offline)]
    [InlineData(DeliveryAgentStatus.Suspended)]
    public void An_agent_who_cannot_work_counts_for_nothing(DeliveryAgentStatus state)
    {
        var period = Period(state, At("18:00"), lastSeenAt: At("18:40"), endedAt: At("19:00"));

        Assert.Equal(TimeSpan.Zero, period.GetCountedTime(At("00:00"), At("23:00")));
    }

    [Theory]
    [InlineData("17:00", "18:00", 0)] // the hour before
    [InlineData("18:00", "19:00", 40)] // the hour it starts in, at 18:20
    [InlineData("19:00", "20:00", 60)] // a whole hour inside it
    [InlineData("20:00", "21:00", 10)] // the hour the agent was last seen in, at 20:10
    [InlineData("21:00", "22:00", 0)] // the hour after
    public void Only_the_part_inside_the_time_asked_for_counts(string from, string to, int countedMinutes)
    {
        var period = Period(DeliveryAgentStatus.Available, At("18:20"), lastSeenAt: At("20:10"), endedAt: At("20:30"));

        Assert.Equal(TimeSpan.FromMinutes(countedMinutes), period.GetCountedTime(At(from), At(to)));
    }

    [Theory]
    [InlineData("18:40")] // just seen
    [InlineData("18:55")] // exactly the longest absence ago
    public void An_available_agent_is_free_while_seen_within_the_longest_absence(string now)
    {
        var period = Period(DeliveryAgentStatus.Available, At("18:00"), lastSeenAt: At("18:40"));

        Assert.True(period.IsFreeAt(At(now)));
    }

    [Fact]
    public void An_available_agent_away_one_tick_longer_is_not_free()
    {
        var period = Period(DeliveryAgentStatus.Available, At("18:00"), lastSeenAt: At("18:40"));

        Assert.False(period.IsFreeAt(At("18:55").AddTicks(1)));
    }

    [Fact]
    public void An_agent_nobody_has_seen_in_the_period_is_not_free()
    {
        var period = Period(DeliveryAgentStatus.Available, At("18:00"));

        Assert.False(period.IsFreeAt(At("18:00")));
    }

    [Fact]
    public void A_period_that_has_ended_says_nothing_about_being_free_now()
    {
        var period = Period(DeliveryAgentStatus.Available, At("18:00"), lastSeenAt: At("18:40"), endedAt: At("18:41"));

        Assert.False(period.IsFreeAt(At("18:42")));
    }

    [Theory]
    [InlineData(DeliveryAgentStatus.Busy)]
    [InlineData(DeliveryAgentStatus.Offline)]
    [InlineData(DeliveryAgentStatus.Suspended)]
    public void Only_an_available_agent_is_free(DeliveryAgentStatus state)
    {
        var period = Period(state, At("18:00"), lastSeenAt: At("18:40"));

        Assert.False(period.IsFreeAt(At("18:41")));
    }

    private static AvailabilityPeriod Period(
        DeliveryAgentStatus state,
        DateTime startedAt,
        DateTime? lastSeenAt = null,
        DateTime? endedAt = null) => new(AgentId, state, startedAt, lastSeenAt, endedAt);

    private static DateTime At(string time) =>
        DateTime.SpecifyKind(new DateTime(2026, 12, 30) + TimeSpan.Parse(time), DateTimeKind.Utc);
}
