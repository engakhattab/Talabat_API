using Microsoft.Extensions.DependencyInjection;
using Talabat.Application.AdminAgents;
using Talabat.Application.AdminOrders;
using Talabat.Application.AdminOverview;
using Talabat.Application.Basket.AddItem;
using Talabat.Application.Basket.ClearCart;
using Talabat.Application.Basket.GetCart;
using Talabat.Application.Basket.RemoveItem;
using Talabat.Application.Basket.UpdateQuantity;
using Talabat.Application.Catalog.BrowseRestaurants;
using Talabat.Application.Catalog.GetRestaurantMenu;
using Talabat.Application.RestaurantOwners.GetMyRestaurant;
using Talabat.Application.RestaurantOwners.GetMyRestaurants;
using Talabat.Application.RestaurantOwners.GetActiveOrders;
using Talabat.Application.RestaurantOwners.GetRestaurantOrderHistory;
using Talabat.Application.RestaurantOwners.GetOwnedOrder;
using Talabat.Application.RestaurantOwners.CatalogCommands;
using Talabat.Application.RestaurantOwners.GetOwnedProducts;
using Talabat.Application.RestaurantOwners.OrderCommands;
using Talabat.Application.RestaurantOwners.RestaurantSettings;
using Talabat.Application.Customers.AddAddress;
using Talabat.Application.Customers.CreateProfile;
using Talabat.Application.Customers.GetProfile;
using Talabat.Application.Customers.RemoveAddress;
using Talabat.Application.Customers.SetDefaultAddress;
using Talabat.Application.Customers.UpdateProfile;
using Talabat.Application.DeliveryAgents.EndDeliveryForAgent;
using Talabat.Application.DeliveryAgents.AssignDelivery;
using Talabat.Application.DeliveryAgents.ApplicantProfile;
using Talabat.Application.DeliveryAgents.ApplicationReview;
using Talabat.Application.DeliveryAgents.GetActiveDelivery;
using Talabat.Application.DeliveryAgents.GetDeliveryHistory;
using Talabat.Application.DeliveryAgents.GetPendingDeliveries;
using Talabat.Application.DeliveryAgents.GetCurrentStatus;
using Talabat.Application.Deliveries.CreateForOrder;
using Talabat.Application.DeliveryAgents.GoOffline;
using Talabat.Application.DeliveryAgents.GoOnline;
using Talabat.Application.DeliveryAgents.ProgressArrive;
using Talabat.Application.DeliveryAgents.ProgressDeliver;
using Talabat.Application.DeliveryAgents.ProgressFail;
using Talabat.Application.DeliveryAgents.ProgressOutForDelivery;
using Talabat.Application.DeliveryAgents.ProgressPickup;
using Talabat.Application.DeliveryAgents.ProgressRelease;
using Talabat.Application.DeliveryAgents.SendAgent;
using Talabat.Application.DeliveryAgents.UpdateLocation;
using Talabat.Application.Fulfillment.AcceptOrder;
using Talabat.Application.Fulfillment.MarkReady;
using Talabat.Application.Fulfillment.CancelOrder;
using Talabat.Application.Fulfillment.RejectOrder;
using Talabat.Application.Fulfillment.StartPreparing;
using Talabat.Application.Ordering.CancelOrder;
using Talabat.Application.Ordering.Checkout;
using Talabat.Application.Ordering.GetOrderDetails;
using Talabat.Application.Ordering.GetOrderHistory;
using Talabat.Application.RecordEntries;
using Talabat.Domain.DomainServices.Checkout;
using Talabat.Domain.DomainServices.DeliveryManagement;
using Talabat.Domain.DomainServices.StuckOrders;

namespace Talabat.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        // Catalog
        services.AddScoped<BrowseRestaurantsHandler>();
        services.AddScoped<GetRestaurantMenuHandler>();
        services.AddScoped<GetMyRestaurantsHandler>();
        services.AddScoped<GetMyRestaurantHandler>();
        services.AddScoped<GetActiveOrdersHandler>();
        services.AddScoped<GetRestaurantOrderHistoryHandler>();
        services.AddScoped<GetOwnedOrderHandler>();

        // Basket
        services.AddScoped<GetCartHandler>();
        services.AddScoped<AddCartItemHandler>();
        services.AddScoped<UpdateCartItemQuantityHandler>();
        services.AddScoped<RemoveCartItemHandler>();
        services.AddScoped<ClearCartHandler>();

        // Customer Profile
        services.AddScoped<GetCustomerProfileHandler>();
        services.AddScoped<UpdateCustomerProfileHandler>();
        services.AddScoped<CreateCustomerProfileHandler>();
        services.AddScoped<AddCustomerAddressHandler>();
        services.AddScoped<RemoveCustomerAddressHandler>();
        services.AddScoped<SetDefaultCustomerAddressHandler>();

        // Ordering
        services.AddScoped<CheckoutHandler>();
        services.AddScoped<GetOrderHistoryHandler>();
        services.AddScoped<GetOrderDetailsHandler>();
        services.AddScoped<CancelOrderHandler>();

        // Delivery Agents — Status (US1)
        services.AddScoped<GetDeliveryApplicantProfileHandler>();
        services.AddScoped<UpdateDeliveryApplicantProfileHandler>();
        services.AddScoped<ListDeliveryAgentApplicationsHandler>();
        services.AddScoped<GetDeliveryAgentApplicationHandler>();
        services.AddScoped<GoOnlineHandler>();
        services.AddScoped<GoOfflineHandler>();
        services.AddScoped<GetCurrentDeliveryAgentStatusHandler>();

        // Delivery Agents — Location (US2)
        services.AddScoped<UpdateLocationHandler>();

        // Delivery Agents — Assignment (US3)
        services.AddScoped<AssignDeliveryAgentHandler>();

        // Delivery Agents — Lifecycle (US4, US5, US6)
        services.AddScoped<ArrivedAtRestaurantHandler>();
        services.AddScoped<PickUpOrderHandler>();
        services.AddScoped<OutForDeliveryHandler>();
        services.AddScoped<DeliverOrderHandler>();
        services.AddScoped<ReleaseDeliveryHandler>();
        services.AddScoped<SendAgentHandler>();
        services.AddScoped<FailDeliveryHandler>();
        services.AddScoped<EndDeliveryForAgentHandler>();

        // Delivery Agents — Queries (US7, US8, US9)
        services.AddScoped<GetActiveDeliveryHandler>();
        services.AddScoped<GetPendingDeliveriesHandler>();
        services.AddScoped<GetDeliveryHistoryHandler>();

        // Deliveries
        services.AddScoped<CreateDeliveryForOrderHandler>();

        // Fulfillment (restaurant side of the order lifecycle)
        services.AddScoped<AcceptOrderHandler>();
        services.AddScoped<StartPreparingHandler>();
        services.AddScoped<MarkReadyHandler>();
        services.AddScoped<RejectOrderHandler>();
        services.AddScoped<CancelFulfillmentHandler>();

        // Restaurant Owner order commands: the ownership check, then the fulfillment use cases above as the restaurant
        services.AddScoped<OwnedOrderScope>();
        services.AddScoped<OwnerAcceptOrderHandler>();
        services.AddScoped<OwnerRejectOrderHandler>();
        services.AddScoped<OwnerStartPreparingHandler>();
        services.AddScoped<OwnerMarkReadyHandler>();
        services.AddScoped<OwnerCancelOrderHandler>();

        // Restaurant Owner settings commands: an ownership-scoped load, one transition, one save
        services.AddScoped<OwnedRestaurantScope>();
        services.AddScoped<PauseRestaurantHandler>();
        services.AddScoped<ResumeRestaurantHandler>();
        services.AddScoped<UpdateOpeningHoursHandler>();
        services.AddScoped<UpdateDescriptionHandler>();

        // Restaurant Owner catalog: the read, then one handler per product command over the same scope
        services.AddScoped<GetOwnedProductsHandler>();
        services.AddScoped<AddProductHandler>();
        services.AddScoped<UpdateProductHandler>();
        services.AddScoped<SetProductAvailabilityHandler>();
        services.AddScoped<RemoveProductHandler>();

        // The Admin's orders
        services.AddScoped<BrowseOrdersHandler>();
        services.AddScoped<GetOrderForAdminHandler>();
        services.AddScoped<BrowseStuckOrdersHandler>();
        services.AddScoped<TakeHandlingHandler>();
        services.AddScoped<ResolveDeliveryHandler>();

        // The Admin's Delivery Agents
        services.AddScoped<BrowseAgentsHandler>();

        // Tonight's counts
        services.AddScoped<GetOverviewHandler>();

        // The Record
        services.AddScoped<BrowseRecordHandler>();

        // Domain Services
        services.AddScoped<CheckoutDomainService>();
        services.AddScoped<DeliveryAssignmentDomainService>();
        services.AddScoped<StuckOrderDomainService>();

        return services;
    }
}
