using System.Globalization;
using Talabat.Infrastructure.Development.E2E;

namespace Talabat.Identity;

internal sealed record E2EProvisioningCommand(
    bool IsRequested,
    E2EProvisioningOperation? Operation,
    string? Error,
    int? AdvanceOrderId = null,
    E2EAdvanceTarget? AdvanceTarget = null)
{
    private const string SupportedOperations =
        "prepare, make-negative-product-unavailable, restore, advance-order, prepare-delivery, restore-delivery";

    private const string AdvanceTargets =
        "Accepted, Preparing, ReadyForPickup, PickedUp, OutForDelivery or Delivered";

    public static E2EProvisioningCommand Parse(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        var commandIndexes = IndexesOf(args, "--e2e-provision");

        if (commandIndexes.Count == 0)
        {
            return new E2EProvisioningCommand(false, null, null);
        }

        if (commandIndexes.Count != 1 || commandIndexes[0] + 1 >= args.Length)
        {
            return Invalid("Use --e2e-provision <operation> --output json.");
        }

        var output = SingleValue(args, "--output");
        if (!string.Equals(output, "json", StringComparison.OrdinalIgnoreCase))
        {
            return Invalid("Provisioning requires exactly --output json.");
        }

        var operation = args[commandIndexes[0] + 1].ToLowerInvariant() switch
        {
            "prepare" => E2EProvisioningOperation.Prepare,
            "make-negative-product-unavailable" =>
                E2EProvisioningOperation.MakeNegativeProductUnavailable,
            "restore" => E2EProvisioningOperation.Restore,
            "advance-order" => E2EProvisioningOperation.AdvanceOrder,
            "prepare-delivery" => E2EProvisioningOperation.PrepareDelivery,
            "restore-delivery" => E2EProvisioningOperation.RestoreDelivery,
            _ => (E2EProvisioningOperation?)null
        };

        if (operation is null)
        {
            return Invalid($"The requested E2E provisioning operation is not supported. Operations: {SupportedOperations}.");
        }

        if (operation != E2EProvisioningOperation.AdvanceOrder)
        {
            return args.Length == 4
                ? new E2EProvisioningCommand(true, operation, null)
                : Invalid("Provisioning requires exactly --output json.");
        }

        return ParseAdvanceOrder(args);
    }

    private static E2EProvisioningCommand ParseAdvanceOrder(string[] args)
    {
        const string usage =
            "Use --e2e-provision advance-order --order <id> --to <state> --output json.";

        if (args.Length != 8)
        {
            return Invalid(usage);
        }

        var order = SingleValue(args, "--order");
        if (!int.TryParse(order, NumberStyles.None, CultureInfo.InvariantCulture, out var orderId) || orderId <= 0)
        {
            return Invalid($"{usage} The order id must be a positive whole number.");
        }

        var to = SingleValue(args, "--to");
        if (to is null
            || to.Any(char.IsDigit)
            || !Enum.TryParse<E2EAdvanceTarget>(to, ignoreCase: true, out var target))
        {
            return Invalid($"{usage} The target state must be one of {AdvanceTargets}.");
        }

        return new E2EProvisioningCommand(true, E2EProvisioningOperation.AdvanceOrder, null, orderId, target);
    }

    public async Task<int> RunAsync(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);

        try
        {
            await using var scope = services.CreateAsyncScope();

            if (Operation == E2EProvisioningOperation.AdvanceOrder)
            {
                var advancer = scope.ServiceProvider.GetRequiredService<IE2EOrderAdvancer>();
                var advanced = await advancer.AdvanceAsync(AdvanceOrderId!.Value, AdvanceTarget!.Value);
                Console.Out.WriteLine(E2EProvisioningJson.Serialize(advanced));
                return 0;
            }

            if (Operation == E2EProvisioningOperation.PrepareDelivery)
            {
                var fixtures = scope.ServiceProvider.GetRequiredService<IE2EDeliveryFixtures>();
                var prepared = await fixtures.PrepareAsync();
                Console.Out.WriteLine(E2EProvisioningJson.Serialize(prepared));
                return 0;
            }

            if (Operation == E2EProvisioningOperation.RestoreDelivery)
            {
                var fixtures = scope.ServiceProvider.GetRequiredService<IE2EDeliveryFixtures>();
                var restored = await fixtures.RestoreAsync();
                Console.Out.WriteLine(E2EProvisioningJson.Serialize(restored));
                return 0;
            }

            var provisioner = scope.ServiceProvider.GetRequiredService<IE2EProvisioner>();
            var result = await provisioner.ExecuteAsync(Operation!.Value);
            Console.Out.WriteLine(E2EProvisioningJson.Serialize(result));
            return 0;
        }
        catch (E2EProvisioningException exception)
        {
            Console.Error.WriteLine(
                $"E2E provisioning failed [{exception.Code}]: {exception.Message}");
            return 1;
        }
        catch (OperationCanceledException)
        {
            Console.Error.WriteLine("E2E provisioning failed [operation_cancelled].");
            return 1;
        }
        catch
        {
            Console.Error.WriteLine(
                "E2E provisioning failed [unexpected_failure]. No fixture changes were committed.");
            return 1;
        }
    }

    private static List<int> IndexesOf(string[] args, string flag)
    {
        return args
            .Select((value, index) => (value, index))
            .Where(item => string.Equals(item.value, flag, StringComparison.OrdinalIgnoreCase))
            .Select(item => item.index)
            .ToList();
    }

    /// <summary>The value after <paramref name="flag"/>, or null when it is missing, repeated or has no value.</summary>
    private static string? SingleValue(string[] args, string flag)
    {
        var indexes = IndexesOf(args, flag);
        return indexes.Count == 1 && indexes[0] + 1 < args.Length ? args[indexes[0] + 1] : null;
    }

    private static E2EProvisioningCommand Invalid(string error)
    {
        return new E2EProvisioningCommand(true, null, error);
    }
}
