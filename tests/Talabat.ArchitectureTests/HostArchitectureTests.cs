using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace Talabat.ArchitectureTests;

/// <summary>
/// Phase 6 T1: the hosts share their plumbing through <c>Talabat.Api.Shared</c> and stay independent of each other.
/// The rules read the project files, not the compiled assemblies: the compiler drops a reference nobody uses yet, so
/// an assembly check would miss a forbidden reference until the day it is used. Hosts are discovered by their Web SDK,
/// so a new host is covered without editing this file.
/// </summary>
public sealed class HostArchitectureTests
{
    private const string SharedProject = "Talabat.Api.Shared";
    private const string IdentityProject = "Talabat.Identity";

    private static readonly string SourceRoot = FindSourceRoot();

    private static readonly string[] SharedPlumbingTypes =
    [
        "ScopeRequirement",
        "ScopeHandler",
        "UseCaseResultExtensions",
        "ValidationProblems",
        "DomainExceptionHandler",
        "PersistedCapabilityRequirement",
        "PersistedCapabilityHandler",
        "TokenCurrentUser"
    ];

    [Fact]
    public void ApiShared_references_only_the_Application_project_and_the_AspNetCore_framework()
    {
        var path = Path.Combine(SourceRoot, SharedProject, $"{SharedProject}.csproj");
        Assert.True(File.Exists(path), $"{SharedProject} does not exist (expected at {path}).");

        var project = XDocument.Load(path);

        Assert.Equal(["Talabat.Application"], ProjectReferences(project));
        Assert.Equal(["Microsoft.AspNetCore.App"], Includes(project, "FrameworkReference"));
        Assert.Empty(Includes(project, "PackageReference"));
        Assert.Empty(Includes(project, "Reference"));
    }

    [Fact]
    public void No_host_references_another_host()
    {
        var hosts = FindHosts();

        var violations = hosts
            .SelectMany(host => ProjectReferences(host.Project)
                .Where(reference => hosts.Any(other => other.Name == reference))
                .Select(reference => $"{host.Name} -> {reference}"))
            .ToList();

        Assert.True(violations.Count == 0, $"Hosts reference other hosts: {string.Join(", ", violations)}");
    }

    [Fact]
    public void Every_API_host_references_ApiShared()
    {
        var missing = FindHosts()
            .Where(host => host.Name != IdentityProject)
            .Where(host => !ProjectReferences(host.Project).Contains(SharedProject))
            .Select(host => host.Name)
            .ToList();

        Assert.True(missing.Count == 0, $"API hosts without {SharedProject}: {string.Join(", ", missing)}");
    }

    [Fact]
    public void No_host_declares_its_own_copy_of_the_shared_plumbing()
    {
        var declaration = new Regex($@"\bclass\s+({string.Join('|', SharedPlumbingTypes)})\b");

        var copies = FindHosts()
            .SelectMany(host => SourceFiles(host.Directory))
            .Where(file => declaration.IsMatch(File.ReadAllText(file)))
            .Select(file => Path.GetRelativePath(SourceRoot, file))
            .ToList();

        Assert.True(copies.Count == 0, $"Copies of shared plumbing: {string.Join(", ", copies)}");
    }

    private static IReadOnlyList<Host> FindHosts()
    {
        var hosts = Directory.EnumerateDirectories(SourceRoot)
            .SelectMany(directory => Directory.EnumerateFiles(directory, "*.csproj"))
            .Select(path => new Host(
                Path.GetFileNameWithoutExtension(path),
                Path.GetDirectoryName(path)!,
                XDocument.Load(path)))
            .Where(host => (string?)host.Project.Root!.Attribute("Sdk") == "Microsoft.NET.Sdk.Web")
            .ToList();

        // Guards the rules against passing because discovery silently found nothing.
        var names = hosts.Select(host => host.Name).ToList();
        Assert.Contains("Talabat.Customer.API", names);
        Assert.Contains("Talabat.Delivery.API", names);
        Assert.Contains("Talabat.Admin.API", names);
        Assert.Contains("Talabat.RestaurantOwner.API", names);
        Assert.Contains(IdentityProject, names);

        return hosts;
    }

    private static IEnumerable<string> SourceFiles(string directory)
    {
        return Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories)
            .Where(file => !Path.GetRelativePath(directory, file)
                .Split(Path.DirectorySeparatorChar)
                .Any(segment => segment is "bin" or "obj"));
    }

    private static List<string> ProjectReferences(XDocument project)
    {
        // Project files use Windows separators; normalise so the rule also runs on the Linux CI agent.
        return Includes(project, "ProjectReference")
            .Select(include => Path.GetFileNameWithoutExtension(include.Replace('\\', '/')))
            .ToList();
    }

    private static List<string> Includes(XDocument project, string itemName)
    {
        return project.Descendants(itemName)
            .Select(item => (string?)item.Attribute("Include") ?? string.Empty)
            .ToList();
    }

    private static string FindSourceRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, "src", "Talabat");
            if (File.Exists(Path.Combine(candidate, "Talabat.slnx")))
            {
                return candidate;
            }
        }

        throw new DirectoryNotFoundException($"Could not locate src/Talabat from {AppContext.BaseDirectory}");
    }

    private sealed record Host(string Name, string Directory, XDocument Project);
}
