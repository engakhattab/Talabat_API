using System.Text.Json;
using System.Text.Json.Serialization;

namespace Talabat.Infrastructure.Development.E2E;

public enum E2EProvisioningOperation
{
    Prepare,
    MakeNegativeProductUnavailable,
    Restore,
    AdvanceOrder,
    PrepareDelivery,
    RestoreDelivery
}

public interface IE2EProvisioner
{
    Task<E2EProvisioningResult> ExecuteAsync(
        E2EProvisioningOperation operation,
        CancellationToken cancellationToken = default);
}

public sealed record E2EProvisioningResult(
    int Version,
    string Operation,
    string Environment,
    E2ECustomerResult Customer,
    E2EAddressesResult Addresses,
    E2ECatalogResult Catalog,
    E2EStaffResult? Admin = null,
    E2EStaffResult? DeliveryAgent = null,
    E2ERestaurantOwnerResult? RestaurantOwner = null);

/// <summary>A provisioned test Admin or test delivery agent. Never carries a password.</summary>
public sealed record E2EStaffResult(int Id, string Email);

/// <summary>The provisioned test Restaurant Owner and the restaurant they own. Never carries a password.</summary>
public sealed record E2ERestaurantOwnerResult(int Id, string Email, int RestaurantId);

/// <summary>The states <c>advance-order</c> can drive an order to (design D14).</summary>
public enum E2EAdvanceTarget
{
    Accepted,
    Preparing,
    ReadyForPickup,
    PickedUp,
    OutForDelivery,
    Delivered
}

public interface IE2EOrderAdvancer
{
    Task<E2EOrderAdvanceResult> AdvanceAsync(
        int orderId,
        E2EAdvanceTarget target,
        CancellationToken cancellationToken = default);
}

public sealed record E2EOrderAdvanceResult(
    int Version,
    string Operation,
    string Environment,
    int OrderId,
    string Target,
    string Status,
    string? DeliveryStatus);

public sealed record E2ECustomerResult(string Email, string DisplayName);

public sealed record E2EAddressesResult(
    E2EAddressResult Default,
    E2EAddressResult Alternate);

public sealed record E2EAddressResult(int Id, string Label);

public sealed record E2ECatalogResult(
    E2ERestaurantResult Restaurant,
    E2EProductResult HappyProduct,
    E2EProductResult NegativeProduct);

public sealed record E2ERestaurantResult(int Id, string Name);

public sealed record E2EProductResult(int Id, string Name, bool Available);

public static class E2EProvisioningJson
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static string Serialize(E2EProvisioningResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return JsonSerializer.Serialize(result, SerializerOptions);
    }

    public static string Serialize(E2EOrderAdvanceResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return JsonSerializer.Serialize(result, SerializerOptions);
    }

    public static string Serialize(E2EDeliveryFixturesResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return JsonSerializer.Serialize(result, SerializerOptions);
    }

    public static string Serialize(E2EDeliveryRestoreResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return JsonSerializer.Serialize(result, SerializerOptions);
    }
}

public sealed class E2EProvisioningException : Exception
{
    public E2EProvisioningException(string code, string safeMessage)
        : base(safeMessage)
    {
        Code = code;
    }

    public string Code { get; }
}

/// <summary>
/// <c>prepare-delivery</c> (design 012): two named, unassigned orders for the Delivery E2E suite, owned by a dedicated
/// marker-owned fixture Customer and created through the real use cases.
/// </summary>
public interface IE2EDeliveryFixtures
{
    Task<E2EDeliveryFixturesResult> PrepareAsync(CancellationToken cancellationToken = default);

    /// <summary><c>restore-delivery</c>: ends every non-terminal fixture-Customer order and frees the test agent.</summary>
    Task<E2EDeliveryRestoreResult> RestoreAsync(CancellationToken cancellationToken = default);
}

/// <summary>Versioned output of the Delivery fixture operations: ids only, never credentials or Customer PII.</summary>
public sealed record E2EDeliveryFixturesResult(
    int SchemaVersion,
    string Operation,
    bool Healed,
    E2EStaffResult Agent,
    E2ERestaurantResult Restaurant,
    E2EDeliveryFixtureOrders Orders);

public sealed record E2EDeliveryFixtureOrders(E2EDeliveryFixtureOrder NotReady, E2EDeliveryFixtureOrder ReadyForPickup);

public sealed record E2EDeliveryFixtureOrder(int OrderId, int DeliveryId);

/// <summary>Versioned output of <c>restore-delivery</c>: the test agent only.</summary>
public sealed record E2EDeliveryRestoreResult(int SchemaVersion, string Operation, E2EStaffResult Agent);
