using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Talabat.Admin.API.Tests.Infrastructure;

/// <summary>Checks what a route answered. A wrong answer is reported with its body.</summary>
public static class Answers
{
    public static async Task<JsonElement> AssertOkAsync(this HttpResponseMessage response)
    {
        Assert.True(
            response.StatusCode == HttpStatusCode.OK,
            $"Answered {response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    public static async Task AssertProblemAsync(
        this HttpResponseMessage response, HttpStatusCode status, string errorCode)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == status, $"Answered {response.StatusCode}: {body}");
        using var problem = JsonDocument.Parse(body);
        Assert.Equal(errorCode, problem.RootElement.GetProperty("errorCode").GetString());
    }

    /// <summary>
    /// The held request has read everything and written nothing when the other thing happens, and is refused for it.
    /// </summary>
    public static async Task AssertConflictAsync(
        this AdminWebApplicationFactory factory, Func<Task<HttpResponseMessage>> held, Func<Task> inBetween)
    {
        var hold = factory.SaveGate.HoldNextSaveBeforeWriting();
        var request = held();
        await hold.Reached;
        await inBetween();
        hold.Release();

        using var response = await request;
        await response.AssertProblemAsync(HttpStatusCode.Conflict, "ConcurrencyConflict");
    }
}
