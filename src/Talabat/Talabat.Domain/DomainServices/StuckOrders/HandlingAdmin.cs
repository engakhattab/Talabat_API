namespace Talabat.Domain.DomainServices.StuckOrders;

/// <summary>The Admin who is Handling a Stuck Order.</summary>
public sealed record HandlingAdmin(int Id, string FullName)
{
    /// <summary>
    /// Whether that Admin may take the order: their own again, or someone else's by saying who they take it over from.
    /// That must be the Admin who has it, so a take-over fails when a third Admin has it by then.
    /// </summary>
    public bool CanBeTakenBy(int adminId, int? takeOverFromId) => adminId == Id || takeOverFromId == Id;
}
