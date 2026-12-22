using Talabat.Application.Abstractions;
using Talabat.Application.Common.Results;
using Talabat.Application.Customers.Mapping;
using Talabat.Domain.Exceptions;
using Talabat.Domain.Interfaces;
using Talabat.Domain.ValueObjects;

namespace Talabat.Application.Customers.AddAddress;

public sealed class AddCustomerAddressHandler
{
    private readonly IUserRepository _userRepository;
    private readonly IUnitOfWork _unitOfWork;

    public AddCustomerAddressHandler(
        IUserRepository userRepository,
        IUnitOfWork unitOfWork)
    {
        _userRepository = userRepository ?? throw new ArgumentNullException(nameof(userRepository));
        _unitOfWork = unitOfWork ?? throw new ArgumentNullException(nameof(unitOfWork));
    }

    public async Task<UseCaseResult<AddCustomerAddressResult>> Handle(
        AddCustomerAddressCommand command,
        CancellationToken cancellationToken = default)
    {
        var user = await _userRepository.GetByIdWithAddressesAsync(
            command.CustomerId,
            cancellationToken);

        if (user is null)
        {
            return UseCaseResult<AddCustomerAddressResult>.Failure(
                DomainExceptionMapper.NotFound(
                    ApplicationErrorCodes.CustomerNotFound,
                    "Customer profile was not found."));
        }

        try
        {
            if (command.MakeDefault)
            {
                user.ClearDefaultAddress();
                await _unitOfWork.SaveChangesAsync(cancellationToken);
            }

            var address = new Address(
                command.Street,
                command.City,
                command.BuildingNumber,
                command.Floor);

            var createdAddress = user.AddAddress(
                address,
                command.MakeDefault);

            await _unitOfWork.SaveChangesAsync(cancellationToken);

            return UseCaseResult<AddCustomerAddressResult>.Success(new AddCustomerAddressResult(
                CustomerMapper.ToAddressDetails(createdAddress),
                CustomerMapper.ToProfile(user).Addresses));
        }
        catch (Exception exception) when (exception is DomainException or ArgumentException)
        {
            return UseCaseResult<AddCustomerAddressResult>.Failure(DomainExceptionMapper.Map(exception));
        }
    }
}
