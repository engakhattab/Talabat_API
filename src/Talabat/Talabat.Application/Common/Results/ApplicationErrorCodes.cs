namespace Talabat.Application.Common.Results;

public static class ApplicationErrorCodes
{
    public const string AddressNotFound = nameof(AddressNotFound);
    public const string AgentNotSeenRecently = nameof(AgentNotSeenRecently);
    public const string AgentRequired = nameof(AgentRequired);
    public const string CartExpired = nameof(CartExpired);
    public const string ConcurrencyConflict = nameof(ConcurrencyConflict);
    public const string CartItemNotFound = nameof(CartItemNotFound);
    public const string CartNotActive = nameof(CartNotActive);
    public const string CartNotFound = nameof(CartNotFound);
    public const string CrossRestaurantCart = nameof(CrossRestaurantCart);
    public const string CurrentProductPriceMissing = nameof(CurrentProductPriceMissing);
    public const string CustomerNotFound = nameof(CustomerNotFound);
    public const string DeliveryAlreadyExists = nameof(DeliveryAlreadyExists);
    public const string DeliveryAlreadyResolved = nameof(DeliveryAlreadyResolved);
    public const string DeliveryAgentApplicationNotFound = nameof(DeliveryAgentApplicationNotFound);
    public const string DeliveryNotFailed = nameof(DeliveryNotFailed);
    public const string DeliveryNotFound = nameof(DeliveryNotFound);
    public const string DuplicateAddress = nameof(DuplicateAddress);
    public const string DuplicateProduct = nameof(DuplicateProduct);
    public const string EmptyCart = nameof(EmptyCart);
    public const string FulfillmentNotReady = nameof(FulfillmentNotReady);
    public const string InvalidAddress = nameof(InvalidAddress);
    public const string InvalidCustomerProfile = nameof(InvalidCustomerProfile);
    public const string InvalidOpeningHours = nameof(InvalidOpeningHours);
    public const string InvalidQuantity = nameof(InvalidQuantity);
    public const string ActiveAdminExists = nameof(ActiveAdminExists);
    public const string NoteRequired = nameof(NoteRequired);
    public const string OrderNotFound = nameof(OrderNotFound);
    public const string OrderNoLongerCancellable = nameof(OrderNoLongerCancellable);
    public const string OrderAlreadyHandled = nameof(OrderAlreadyHandled);
    public const string OrderNotStuck = nameof(OrderNotStuck);
    public const string IdentityOperationFailed = nameof(IdentityOperationFailed);
    public const string ProductNotFound = nameof(ProductNotFound);
    public const string ProductUnavailable = nameof(ProductUnavailable);
    public const string ProfileAlreadyExists = nameof(ProfileAlreadyExists);
    public const string ProfileNotCreated = nameof(ProfileNotCreated);
    public const string RestaurantClosed = nameof(RestaurantClosed);
    public const string RestaurantInactive = nameof(RestaurantInactive);
    public const string RestaurantNotFound = nameof(RestaurantNotFound);
    public const string UserNotFound = nameof(UserNotFound);
    public const string ValidationFailed = nameof(ValidationFailed);
}
