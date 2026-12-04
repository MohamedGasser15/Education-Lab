using System.Text.Json;
using EduLab_API.Errors;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace EduLab.Tests.Security;

public class ApiExceptionHandlerTests
{
    [Theory]
    [InlineData(typeof(ArgumentException), 400)]
    [InlineData(typeof(KeyNotFoundException), 404)]
    [InlineData(typeof(UnauthorizedAccessException), 403)]
    [InlineData(typeof(DbUpdateConcurrencyException), 409)]
    [InlineData(typeof(Exception), 500)]
    public async Task MapsErrorsWithoutExposingExceptionText(Type exceptionType, int expectedStatus)
    {
        const string sensitiveMessage = "secret-token-should-not-be-returned";
        var exception = (Exception)Activator.CreateInstance(exceptionType, sensitiveMessage)!;
        var context = new DefaultHttpContext();
        context.TraceIdentifier = "test-trace";
        context.Response.Body = new MemoryStream();

        var handler = new ApiExceptionHandler(NullLogger<ApiExceptionHandler>.Instance);
        Assert.True(await handler.TryHandleAsync(context, exception, CancellationToken.None));

        Assert.Equal(expectedStatus, context.Response.StatusCode);
        Assert.Equal("application/problem+json", context.Response.ContentType);
        context.Response.Body.Position = 0;
        using var document = await JsonDocument.ParseAsync(context.Response.Body);
        var body = document.RootElement;
        Assert.Equal(expectedStatus, body.GetProperty("status").GetInt32());
        Assert.Equal("test-trace", body.GetProperty("traceId").GetString());
        Assert.DoesNotContain(sensitiveMessage, body.ToString());
    }

    [Fact]
    public async Task ClientCancellation_IsNotConvertedToServerError()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var context = new DefaultHttpContext { RequestAborted = cancellation.Token };
        var handler = new ApiExceptionHandler(NullLogger<ApiExceptionHandler>.Instance);

        Assert.False(await handler.TryHandleAsync(context, new OperationCanceledException(), CancellationToken.None));
    }
}
