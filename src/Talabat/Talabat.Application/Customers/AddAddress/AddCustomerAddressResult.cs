using Talabat.Application.Customers.Models;

namespace Talabat.Application.Customers.AddAddress;

/// <summary>
/// The address this request created, and the customer's saved addresses afterwards. Read the new address from
/// <see cref="CreatedAddress"/>: <see cref="Addresses"/> is sorted for display (default first), so position says
/// nothing about age.
/// </summary>
public sealed record AddCustomerAddressResult(
    CustomerAddressDetails CreatedAddress,
    IReadOnlyCollection<CustomerAddressDetails> Addresses);
