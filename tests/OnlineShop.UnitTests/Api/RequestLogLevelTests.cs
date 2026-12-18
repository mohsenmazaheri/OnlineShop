using Microsoft.AspNetCore.Http;
using OnlineShop.Api.Common;
using Serilog.Events;

namespace OnlineShop.UnitTests.Api;

public sealed class RequestLogLevelTests
{
    private static DefaultHttpContext Answered(int status) => new DefaultHttpContext { Response = { StatusCode = status } };

    [Fact]
    public void Server_faults_are_errors_and_bad_requests_are_warnings()
    {
        Assert.Equal(LogEventLevel.Information, RequestLogLevel.For(Answered(200), 1, null));
        Assert.Equal(LogEventLevel.Information, RequestLogLevel.For(Answered(404), 1, null));
        Assert.Equal(LogEventLevel.Error, RequestLogLevel.For(Answered(503), 1, null));
        Assert.Equal(LogEventLevel.Error, RequestLogLevel.For(Answered(200), 1, new InvalidOperationException()));
        Assert.Equal(LogEventLevel.Warning, RequestLogLevel.For(Answered(400), 1, new BadHttpRequestException("Failed to read the body")));
    }
}
