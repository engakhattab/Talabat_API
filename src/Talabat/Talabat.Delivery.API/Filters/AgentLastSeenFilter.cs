using Microsoft.AspNetCore.Mvc.Filters;
using Talabat.Application.Abstractions;

namespace Talabat.Delivery.API.Filters;

/// <summary>
/// Any request an approved agent makes shows that they are there (spec 014, "Availability log"), so the Delivery app
/// needs no change: its normal polling is the signal. Runs for every action, once the caller is authorized and before
/// the body is validated, so a refused request counts too.
/// </summary>
/// <remarks>
/// A filter and not middleware: what follows <c>next()</c> here still runs before the response is written, so the
/// agent's next request always finds it done.
/// </remarks>
public sealed class AgentLastSeenFilter : IAsyncActionFilter
{
    private readonly ICurrentUser _currentUser;
    private readonly IAgentLastSeenRecorder _recorder;
    private readonly ILogger<AgentLastSeenFilter> _logger;

    public AgentLastSeenFilter(
        ICurrentUser currentUser,
        IAgentLastSeenRecorder recorder,
        ILogger<AgentLastSeenFilter> logger)
    {
        _currentUser = currentUser ?? throw new ArgumentNullException(nameof(currentUser));
        _recorder = recorder ?? throw new ArgumentNullException(nameof(recorder));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        // The agent was there in the period this request may be about to end.
        await RecordAsync(context.HttpContext);

        var executed = await next();

        // And they are there in the period it may have started.
        if (executed.Exception is null && !HttpMethods.IsGet(context.HttpContext.Request.Method))
        {
            await RecordAsync(context.HttpContext);
        }
    }

    private async Task RecordAsync(HttpContext httpContext)
    {
        if (_currentUser.AgentId is not int agentId)
        {
            return;
        }

        try
        {
            await _recorder.RecordAsync(agentId, httpContext.RequestAborted);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The log is for figures. Losing one sighting must not cost the agent their request; the next one comes
            // within seconds.
            _logger.LogWarning(exception, "Could not record that agent {AgentId} was seen.", agentId);
        }
    }
}
