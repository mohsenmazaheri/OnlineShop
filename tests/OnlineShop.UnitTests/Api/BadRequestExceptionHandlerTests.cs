using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using OnlineShop.Api.Common;

namespace OnlineShop.UnitTests.Api;

public sealed class BadRequestExceptionHandlerTests
{
    private static (BadRequestExceptionHandler Handler, DefaultHttpContext Context) Create()
    {
        var services = new ServiceCollection().AddLogging().AddProblemDetails().BuildServiceProvider();
        var context = new DefaultHttpContext { RequestServices = services };
        context.Response.Body = new MemoryStream();
        return (new BadRequestExceptionHandler(services.GetRequiredService<IProblemDetailsService>(), NullLogger<BadRequestExceptionHandler>.Instance), context);
    }

    [Fact]
    public async Task A_request_that_cannot_be_bound_answers_400_as_a_problem()
    {
        var (handler, context) = Create();

        var handled = await handler.TryHandleAsync(context,
            new BadHttpRequestException("Required parameter \"string list\" was not provided from query string."), CancellationToken.None);

        Assert.True(handled);
        Assert.Equal(StatusCodes.Status400BadRequest, context.Response.StatusCode);
        context.Response.Body.Position = 0;
        using var body = await JsonDocument.ParseAsync(context.Response.Body);
        Assert.Equal(400, body.RootElement.GetProperty("status").GetInt32());
        Assert.Contains("list", body.RootElement.GetProperty("detail").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Keeps_the_status_of_the_exception_and_leaves_other_errors_alone()
    {
        var (handler, context) = Create();
        Assert.True(await handler.TryHandleAsync(context, new BadHttpRequestException("Too large", StatusCodes.Status413PayloadTooLarge), CancellationToken.None));
        Assert.Equal(StatusCodes.Status413PayloadTooLarge, context.Response.StatusCode);

        var (other, otherContext) = Create();
        Assert.False(await other.TryHandleAsync(otherContext, new InvalidOperationException("bug"), CancellationToken.None));
        Assert.Equal(StatusCodes.Status200OK, otherContext.Response.StatusCode);
    }
}
