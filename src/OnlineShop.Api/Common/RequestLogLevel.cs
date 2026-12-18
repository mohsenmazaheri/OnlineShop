using Serilog.Events;

namespace OnlineShop.Api.Common;

/// <summary>
/// The level of the one-line request log: errors only for real server faults. A request the endpoint could not bind
/// (<see cref="BadHttpRequestException"/>, answered 400 by <see cref="BadRequestExceptionHandler"/>) is the client's
/// mistake and logs as a warning.
/// </summary>
public static class RequestLogLevel
{
    public static LogEventLevel For(HttpContext context, double elapsedMilliseconds, Exception? exception) =>
        exception switch
        {
            BadHttpRequestException => LogEventLevel.Warning,
            not null => LogEventLevel.Error,
            _ when context.Response.StatusCode >= StatusCodes.Status500InternalServerError => LogEventLevel.Error,
            _ => LogEventLevel.Information,
        };
}
