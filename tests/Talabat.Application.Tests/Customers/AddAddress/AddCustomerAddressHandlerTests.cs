using Talabat.Application.Common.Results;
using Talabat.Application.Customers.AddAddress;
using Talabat.Application.Tests.TestDoubles;

namespace Talabat.Application.Tests.Customers.AddAddress;

public sealed class AddCustomerAddressHandlerTests
{
    [Fact]
    public async Task Handle_AddsAddressAndPreservesOneDefault()
    {
        var users = new FakeUserRepository();
        users.Users.Add(TestData.CreateCustomer());
        var handler = new AddCustomerAddressHandler(
            users,
            new FakeUnitOfWork(users));

        var result = await handler.Handle(
            new AddCustomerAddressCommand(1, "Third", "Cairo", "12", null, true));

        Assert.True(result.IsSuccess);
        var defaultAddress = Assert.Single(result.Value.Addresses, address => address.IsDefault);
        Assert.Equal("Third", defaultAddress.Street);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Handle_NamesTheAddressItCreated(bool makeDefault)
    {
        var users = new FakeUserRepository();
        users.Users.Add(TestData.CreateCustomer());
        var handler = new AddCustomerAddressHandler(
            users,
            new FakeUnitOfWork(users));

        var result = await handler.Handle(
            new AddCustomerAddressCommand(1, "Third", "Giza", "12", "4", makeDefault));

        Assert.True(result.IsSuccess);
        var created = result.Value.CreatedAddress;
        Assert.Equal("Third", created.Street);
        Assert.Equal("Giza", created.City);
        Assert.Equal("12", created.BuildingNumber);
        Assert.Equal("4", created.Floor);
        Assert.Equal(makeDefault, created.IsDefault);
    }

    [Fact]
    public async Task Handle_ReturnsDuplicateForNormalizedDuplicateAddress()
    {
        var users = new FakeUserRepository();
        users.Users.Add(TestData.CreateCustomer());
        var handler = new AddCustomerAddressHandler(
            users,
            new FakeUnitOfWork(users));

        var result = await handler.Handle(
            new AddCustomerAddressCommand(1, " street ", "cairo", "10", "2", false));

        Assert.True(result.IsFailure);
        Assert.Equal(ApplicationErrorCodes.DuplicateAddress, result.Error?.Code);
    }

    [Fact]
    public async Task Handle_ReturnsInvalidAddressForMissingRequiredField()
    {
        var users = new FakeUserRepository();
        users.Users.Add(TestData.CreateCustomer());
        var handler = new AddCustomerAddressHandler(
            users,
            new FakeUnitOfWork(users));

        var result = await handler.Handle(
            new AddCustomerAddressCommand(1, "", "Cairo", "10", null, false));

        Assert.True(result.IsFailure);
        Assert.Equal(ApplicationErrorCodes.InvalidAddress, result.Error?.Code);
    }
}
