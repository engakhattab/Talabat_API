namespace Talabat.Identity;

internal sealed record BootstrapAdminCommand(bool IsRequested, string? Email, string? Error)
{
    public static BootstrapAdminCommand Parse(string[] args) => new(false, null, null);

    public Task<int> RunAsync(IServiceProvider services, TextWriter output, TextWriter error) => Task.FromResult(1);
}
