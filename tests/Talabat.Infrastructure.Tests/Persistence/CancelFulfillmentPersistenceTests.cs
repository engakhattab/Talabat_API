using Microsoft.EntityFrameworkCore;
using Talabat.Application.Abstractions;
using Talabat.Application.Fulfillment;
using Talabat.Application.Fulfillment.CancelOrder;
using Talabat.Domain.Aggregates.DeliveryManagement;
using Talabat.Domain.Aggregates.RestaurantOperations;
using Talabat.Domain.Aggregates.Users;
using Talabat.Domain.DomainServices.DeliveryManagement;
using Talabat.Domain.Interfaces;
using Talabat.Tests.Shared;

namespace Talabat.Infrastructure.Tests.Persistence;

[Collection(SqlServerDatabaseCollection.Name)]
public sealed class CancelFulfillmentPersistenceTests
{
    private readonly SqlServerDatabaseFixture _fixture;

    public CancelFulfillmentPersistenceTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    // Design D7, D12, Q20: the cancelled fulfillment, the cancelled delivery and the freed agent commit together,
    // and the delivery stays in the agent's history.
    [Fact]
    public async Task Admin_cancel_after_assignment_saves_fulfillment_delivery_and_agent_together()
    {
        await using var database = await _fixture.CreateDatabaseAsync();
        await using var provider = InfrastructureTestServices.CreateServiceProvider(database.ConnectionString);
        var setupContext = provider.GetRequiredService<TalabatDbContext>();
        var customer = await PersistenceTestData.AddCustomerAsync(setupContext);
        var agent = await PersistenceTestData.AddAvailableAgentAsync(setupContext);
        var adminId = await TestAdmin.AddAsync(setupContext);
        var order = await PersistenceTestData.AddOrderAsync(setupContext, customer.Id);

        var fulfillment = new OrderFulfillment(order.Id, order.RestaurantId, PersistenceTestData.Now, TimeSpan.FromMinutes(10));
        fulfillment.Accept(order.RestaurantId, PersistenceTestData.Now.AddMinutes(1));
        var delivery = new Delivery(
            order.Id,
            customer.Id,
            order.RestaurantId,
            "Cairo Grill",
            PersistenceTestData.DeliveryAddress,
            PersistenceTestData.DeliveryAddress,
            PersistenceTestData.Now.AddMinutes(1));
        new DeliveryAssignmentDomainService().Assign(delivery, agent, PersistenceTestData.Now.AddMinutes(2));
        await setupContext.OrderFulfillments.AddAsync(fulfillment);
        await setupContext.Deliveries.AddAsync(delivery);
        await setupContext.SaveChangesAsync();

        var cancelledAt = PersistenceTestData.Now.AddMinutes(5);
        using (var cancelScope = provider.CreateScope())
        {
            var services = cancelScope.ServiceProvider;
            var handler = new CancelFulfillmentHandler(
                services.GetRequiredService<IOrderFulfillmentRepository>(),
                services.GetRequiredService<IDeliveryRepository>(),
                services.GetRequiredService<IUserRepository>(),
                new DeliveryAssignmentDomainService(),
                services.GetRequiredService<IRecordEntryRepository>(),
                new FixedClock(cancelledAt),
                services.GetRequiredService<IUnitOfWork>());

            var result = await handler.Handle(new CancelFulfillmentCommand(
                order.Id, new FulfillmentActor.Admin(adminId), FulfillmentReasonCode.CustomerRequested, "Called support"));

            Assert.True(result.IsSuccess);
        }

        await using var verificationContext = database.CreateContext();
        var savedFulfillment = await verificationContext.OrderFulfillments.SingleAsync(item => item.OrderId == order.Id);
        var savedDelivery = await verificationContext.Deliveries.SingleAsync(item => item.OrderId == order.Id);
        var savedAgent = await verificationContext.Users.SingleAsync(item => item.Id == agent.Id);

        Assert.Equal(OrderFulfillmentStatus.Cancelled, savedFulfillment.Status);
        Assert.Equal(CancellationActor.Admin, savedFulfillment.CancelledBy);
        Assert.Equal(FulfillmentReasonCode.CustomerRequested, savedFulfillment.ReasonCode);
        Assert.Equal(DeliveryStatus.Cancelled, savedDelivery.Status);
        Assert.Equal(cancelledAt, DateTime.SpecifyKind(savedDelivery.CancelledAt!.Value, DateTimeKind.Utc));
        Assert.Equal(agent.Id, savedDelivery.AssignedAgentId);
        Assert.Equal(DeliveryAgentStatus.Available, savedAgent.DeliveryAgentStatus);
    }

    private sealed class FixedClock(DateTime utcNow) : IClock
    {
        public DateTime UtcNow { get; } = utcNow;
    }
}
