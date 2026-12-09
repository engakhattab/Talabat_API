using System.Text.Json;
using Xunit;

namespace Talabat.Tests.Shared;

/// <summary>
/// Committed-contract parity for the API hosts (design 012, "Contract parity", Seam 3).
/// Compiled into each API test project as a linked file, so the three hosts share one comparison rule.
/// </summary>
internal static class OpenApiContract
{
    private const int MaxReportedDifferences = 20;

    /// <summary>
    /// Fails unless the committed contract <c>src/Talabat/{hostProjectFolder}/openapi/{fileName}</c> exists and is
    /// semantically equal to <paramref name="runtimeJson"/>.
    /// </summary>
    public static void AssertMatchesCommitted(string runtimeJson, string hostProjectFolder, string fileName)
    {
        var committedPath = Path.Combine(FindRepositoryRoot(), "src", "Talabat", hostProjectFolder, "openapi", fileName);
        AssertMatchesFile(runtimeJson, committedPath, hostProjectFolder);
    }

    /// <summary>
    /// Fails unless <paramref name="committedPath"/> exists and is semantically equal to <paramref name="runtimeJson"/>.
    /// On failure the runtime document is written next to the test assembly so it can be copied over the contract.
    /// </summary>
    public static void AssertMatchesFile(string runtimeJson, string committedPath, string hostProjectFolder)
    {
        var fileName = Path.GetFileName(committedPath);

        if (!File.Exists(committedPath))
        {
            var written = WriteRuntimeDocument(runtimeJson, fileName);
            Assert.Fail(
                $"The committed OpenAPI contract '{fileName}' is missing (expected at {committedPath}). " +
                RegenerateHint(committedPath, hostProjectFolder, written));
        }

        using var committed = JsonDocument.Parse(File.ReadAllText(committedPath));
        using var runtime = JsonDocument.Parse(runtimeJson);
        var differences = FindDifferences(committed.RootElement, runtime.RootElement);

        if (differences.Count > 0)
        {
            var written = WriteRuntimeDocument(runtimeJson, fileName);
            Assert.Fail(
                $"The committed OpenAPI contract '{fileName}' differs from the runtime document " +
                $"({(differences.Count >= MaxReportedDifferences ? $"first {MaxReportedDifferences}" : differences.Count.ToString())} difference(s), committed vs runtime):" +
                Environment.NewLine + string.Join(Environment.NewLine, differences.Select(d => "  - " + d)) +
                Environment.NewLine + RegenerateHint(committedPath, hostProjectFolder, written));
        }
    }

    /// <summary>
    /// Semantic JSON comparison: whitespace and object property order are ignored; array order and every value
    /// (including the JSON kind) count. Returns the JSON paths that differ, at most <see cref="MaxReportedDifferences"/>.
    /// </summary>
    public static IReadOnlyList<string> FindDifferences(JsonElement expected, JsonElement actual)
    {
        throw new NotImplementedException();
    }

    private static string RegenerateHint(string committedPath, string hostProjectFolder, string writtenRuntimePath) =>
        $"To regenerate it, run the {hostProjectFolder} host in Development and save GET /openapi/v1.json to " +
        $"{committedPath} (this test wrote the runtime document to {writtenRuntimePath}; copying that file over the " +
        "contract is equivalent). Commit the regenerated contract on its own, then run `npm run api:copy` in the " +
        "frontend and regenerate its client.";

    private static string WriteRuntimeDocument(string runtimeJson, string fileName)
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "openapi-runtime");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, fileName);
        File.WriteAllText(path, runtimeJson);
        return path;
    }

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "src", "Talabat", "Talabat.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException(
            $"Could not find the repository root (src/Talabat/Talabat.slnx) above {AppContext.BaseDirectory}.");
    }
}
