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
    /// Top-level members that describe where the document was served from, not the API surface: ASP.NET Core builds
    /// <c>servers</c> from the incoming request's scheme and host (<c>http://localhost/</c> under the test host).
    /// </summary>
    private static readonly string[] RequestDependentRootMembers = ["servers"];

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
        var differences = FindDifferences(
            WithoutRootMembers(committed.RootElement, RequestDependentRootMembers),
            WithoutRootMembers(runtime.RootElement, RequestDependentRootMembers));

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
        var differences = new List<string>();
        Compare(expected, actual, "$", differences);
        return differences;
    }

    private static void Compare(JsonElement expected, JsonElement actual, string path, List<string> differences)
    {
        if (differences.Count >= MaxReportedDifferences)
        {
            return;
        }

        if (expected.ValueKind != actual.ValueKind)
        {
            differences.Add($"{path}: committed {Describe(expected)}, runtime {Describe(actual)}");
            return;
        }

        switch (expected.ValueKind)
        {
            case JsonValueKind.Object:
                CompareObjects(expected, actual, path, differences);
                break;

            case JsonValueKind.Array:
                CompareArrays(expected, actual, path, differences);
                break;

            case JsonValueKind.String:
                if (!string.Equals(expected.GetString(), actual.GetString(), StringComparison.Ordinal))
                {
                    differences.Add($"{path}: committed {Describe(expected)}, runtime {Describe(actual)}");
                }
                break;

            case JsonValueKind.Number:
                var sameNumber = expected.TryGetDecimal(out var expectedNumber) && actual.TryGetDecimal(out var actualNumber)
                    ? expectedNumber == actualNumber
                    : expected.GetRawText() == actual.GetRawText();
                if (!sameNumber)
                {
                    differences.Add($"{path}: committed {Describe(expected)}, runtime {Describe(actual)}");
                }
                break;

            // True, False and Null carry no value beyond their kind, which already matched.
        }
    }

    private static void CompareObjects(JsonElement expected, JsonElement actual, string path, List<string> differences)
    {
        var actualProperties = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var property in actual.EnumerateObject())
        {
            actualProperties[property.Name] = property.Value;
        }

        foreach (var property in expected.EnumerateObject())
        {
            var propertyPath = AppendProperty(path, property.Name);
            if (actualProperties.Remove(property.Name, out var actualValue))
            {
                Compare(property.Value, actualValue, propertyPath, differences);
            }
            else if (differences.Count < MaxReportedDifferences)
            {
                differences.Add($"{propertyPath}: missing from the runtime document");
            }
        }

        foreach (var name in actualProperties.Keys)
        {
            if (differences.Count >= MaxReportedDifferences)
            {
                return;
            }

            differences.Add($"{AppendProperty(path, name)}: missing from the committed contract");
        }
    }

    private static void CompareArrays(JsonElement expected, JsonElement actual, string path, List<string> differences)
    {
        var expectedLength = expected.GetArrayLength();
        var actualLength = actual.GetArrayLength();
        if (expectedLength != actualLength)
        {
            differences.Add($"{path}: committed has {expectedLength} item(s), runtime has {actualLength}");
        }

        for (var index = 0; index < Math.Min(expectedLength, actualLength); index++)
        {
            Compare(expected[index], actual[index], $"{path}[{index}]", differences);
        }
    }

    private static string AppendProperty(string path, string name) =>
        name.Length > 0 && name.All(c => char.IsLetterOrDigit(c) || c is '_' or '$')
            ? $"{path}.{name}"
            : $"{path}['{name}']";

    private static string Describe(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => "an object",
        JsonValueKind.Array => $"an array of {element.GetArrayLength()}",
        JsonValueKind.String => JsonSerializer.Serialize(element.GetString()),
        _ => element.GetRawText(),
    };

    private static JsonElement WithoutRootMembers(JsonElement root, IReadOnlyCollection<string> names)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.EnumerateObject().Any(p => names.Contains(p.Name)))
        {
            return root;
        }

        var buffer = new System.Buffers.ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            foreach (var property in root.EnumerateObject().Where(p => !names.Contains(p.Name)))
            {
                property.WriteTo(writer);
            }
            writer.WriteEndObject();
        }

        using var filtered = JsonDocument.Parse(buffer.WrittenMemory);
        return filtered.RootElement.Clone();
    }

    private static string RegenerateHint(string committedPath, string hostProjectFolder, string writtenRuntimePath) =>
        $"To regenerate it, run `dotnet build src/Talabat/{hostProjectFolder} -c Release " +
        "-p:OpenApiGenerateDocumentsOnBuild=true -p:OpenApiDocumentsDirectory=<temp folder>` from the repository root " +
        $"and copy the generated <assembly name>.json to {committedPath}. Commit the regenerated contract on its own, " +
        "then run `npm run api:copy` in the frontend and regenerate its client. " +
        $"(For inspection only, this test wrote the runtime document to {writtenRuntimePath}; do not commit that copy: " +
        "it carries the request-dependent `servers` entry.)";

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
