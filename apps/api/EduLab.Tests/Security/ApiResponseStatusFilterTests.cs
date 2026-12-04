using EduLab_API.Errors;
using EduLab_Application.Common;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using System.Net;
using Xunit;

namespace EduLab.Tests.Security;

public class ApiResponseStatusFilterTests
{
    [Theory]
    [InlineData(403, HttpStatusCode.Forbidden)]
    [InlineData(404, HttpStatusCode.NotFound)]
    [InlineData(500, HttpStatusCode.InternalServerError)]
    public void AlignsEnvelopeWithActualHttpStatus(int status, HttpStatusCode expected)
    {
        var response = ApiResponse<object>.FailResponse("Safe error");
        var actionContext = new ActionContext(new DefaultHttpContext(), new RouteData(), new ActionDescriptor());
        var context = new ResultExecutingContext(actionContext, new List<IFilterMetadata>(),
            new ObjectResult(response) { StatusCode = status }, new object());

        new ApiResponseStatusFilter().OnResultExecuting(context);

        Assert.Equal(expected, response.StatusCode);
    }
}
