using Talabat.Identity;
using Talabat.Infrastructure.Development.E2E;

namespace Talabat.Identity.Tests;

public sealed class E2EProvisioningCommandTests
{
    [Fact]
    public void Advance_order_parses_the_order_and_target()
    {
        var command = E2EProvisioningCommand.Parse(
            ["--e2e-provision", "advance-order", "--order", "42", "--to", "ReadyForPickup", "--output", "json"]);

        Assert.True(command.IsRequested);
        Assert.Null(command.Error);
        Assert.Equal(E2EProvisioningOperation.AdvanceOrder, command.Operation);
        Assert.Equal(42, command.AdvanceOrderId);
        Assert.Equal(E2EAdvanceTarget.ReadyForPickup, command.AdvanceTarget);
    }

    [Theory]
    [InlineData("--e2e-provision", "advance-order", "--order", "42", "--to", "Placed", "--output", "json")]
    [InlineData("--e2e-provision", "advance-order", "--order", "42", "--to", "Cancelled", "--output", "json")]
    [InlineData("--e2e-provision", "advance-order", "--order", "abc", "--to", "Delivered", "--output", "json")]
    [InlineData("--e2e-provision", "advance-order", "--order", "0", "--to", "Delivered", "--output", "json")]
    [InlineData("--e2e-provision", "advance-order", "--to", "Delivered", "--output", "json")]
    [InlineData("--e2e-provision", "advance-order", "--order", "42", "--output", "json")]
    [InlineData("--e2e-provision", "prepare", "--order", "42", "--output", "json")]
    public void Advance_order_with_a_missing_or_invalid_argument_is_refused_with_a_clear_error(params string[] args)
    {
        var command = E2EProvisioningCommand.Parse(args);

        Assert.True(command.IsRequested);
        Assert.Null(command.Operation);
        Assert.False(string.IsNullOrWhiteSpace(command.Error));
    }

    [Fact]
    public void Prepare_delivery_is_recognised()
    {
        var command = E2EProvisioningCommand.Parse(["--e2e-provision", "prepare-delivery", "--output", "json"]);

        Assert.True(command.IsRequested);
        Assert.Equal(E2EProvisioningOperation.PrepareDelivery, command.Operation);
        Assert.Null(command.Error);
    }

    [Fact]
    public void Prepare_delivery_with_extra_arguments_is_refused()
    {
        var command = E2EProvisioningCommand.Parse(
            ["--e2e-provision", "prepare-delivery", "--order", "1", "--output", "json"]);

        Assert.Null(command.Operation);
        Assert.False(string.IsNullOrWhiteSpace(command.Error));
    }

    [Fact]
    public void Usage_for_an_unknown_operation_lists_prepare_delivery()
    {
        var command = E2EProvisioningCommand.Parse(["--e2e-provision", "nope", "--output", "json"]);

        Assert.Null(command.Operation);
        Assert.Contains("prepare-delivery", command.Error);
        Assert.Contains("restore-delivery", command.Error);
        Assert.Contains("advance-order", command.Error);
    }

    [Fact]
    public void Restore_delivery_is_recognised()
    {
        var command = E2EProvisioningCommand.Parse(["--e2e-provision", "restore-delivery", "--output", "json"]);

        Assert.True(command.IsRequested);
        Assert.Equal(E2EProvisioningOperation.RestoreDelivery, command.Operation);
        Assert.Null(command.Error);
    }

    [Fact]
    public void Restore_delivery_with_extra_arguments_is_refused()
    {
        var command = E2EProvisioningCommand.Parse(
            ["--e2e-provision", "restore-delivery", "--order", "1", "--output", "json"]);

        Assert.Null(command.Operation);
        Assert.False(string.IsNullOrWhiteSpace(command.Error));
    }

    [Fact]
    public void Existing_operations_still_parse()
    {
        var command = E2EProvisioningCommand.Parse(["--e2e-provision", "prepare", "--output", "json"]);

        Assert.Equal(E2EProvisioningOperation.Prepare, command.Operation);
        Assert.Null(command.Error);
    }
}
