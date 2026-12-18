using Microsoft.AspNetCore.Diagnostics;

namespace OnlineShop.Api.Common;

/// <summary>
/// A <see cref="BadHttpRequestException"/> is the client's mistake: a body over the size limit (413) while an upload is
/// read, or a request an endpoint cannot bind when minimal APIs throw for it. This answers with its status as a problem,
/// instead of a 500 and an error in the log.
/// </summary>
public sealed partial class BadRequestExceptionHandler(IProblemDetailsService problems, ILogger<BadRequestExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        if (exception is not BadHttpRequestException bad)
            return false;

        LogBadRequest(logger, httpContext.Request.Method, httpContext.Request.Path, bad.Message);
        httpContext.Response.StatusCode = bad.StatusCode;
        return await problems.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            Exception = exception,
            ProblemDetails = { Status = bad.StatusCode, Title = "The request is not valid.", Detail = bad.Message },
        });
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Bad request {Method} {Path}: {Reason}")]
    private static partial void LogBadRequest(ILogger logger, string method, PathString path, string reason);
}
