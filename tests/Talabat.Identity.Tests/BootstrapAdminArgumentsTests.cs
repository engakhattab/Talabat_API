namespace Talabat.Identity.Tests;

/// <summary>
/// P8-T2, spec 014 "The first Admin": which command lines ask for <c>--bootstrap-admin</c>. Reading them needs no host
/// and no database, so these are apart from <see cref="BootstrapAdminCommandTests"/>.
/// </summary>
public sealed class BootstrapAdminArgumentsTests
{
    [Fact]
    public void The_flag_with_one_email_is_a_request()
    {
        var command = BootstrapAdminCommand.Parse(["--bootstrap-admin", "first@example.com"]);

        Assert.True(command.IsRequested);
        Assert.Equal("first@example.com", command.Email);
        Assert.Null(command.Error);
    }

    [Theory]
    [InlineData]
    [InlineData("--e2e-provision", "prepare", "--output", "json")]
    public void Without_the_flag_nothing_is_requested(params string[] args)
    {
        Assert.False(BootstrapAdminCommand.Parse(args).IsRequested);
    }

    [Theory]
    [InlineData("--bootstrap-admin")]
    [InlineData("--bootstrap-admin", " ")]
    [InlineData("--bootstrap-admin", "--output")]
    [InlineData("first@example.com", "--bootstrap-admin")]
    [InlineData("--bootstrap-admin", "a@example.com", "b@example.com")]
    [InlineData("--bootstrap-admin", "a@example.com", "--bootstrap-admin", "b@example.com")]
    [InlineData("--bootstrap-admin", "a@example.com", "--e2e-provision", "prepare", "--output", "json")]
    public void Any_other_use_of_the_flag_is_invalid(params string[] args)
    {
        var command = BootstrapAdminCommand.Parse(args);

        Assert.True(command.IsRequested);
        Assert.Null(command.Email);
        Assert.False(string.IsNullOrWhiteSpace(command.Error));
    }
}
