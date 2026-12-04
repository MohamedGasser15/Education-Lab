using EduLab_Application.Common;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using System.Net;

namespace EduLab_API.Errors;

/// <summary>Keeps the legacy response envelope's status aligned with the HTTP response.</summary>
public sealed class ApiResponseStatusFilter : IResultFilter
{
    public void OnResultExecuting(ResultExecutingContext context)
    {
        if (context.Result is ObjectResult { Value: IApiResponseStatus response } result)
            response.StatusCode = (HttpStatusCode)(result.StatusCode ?? StatusCodes.Status200OK);
    }

    public void OnResultExecuted(ResultExecutedContext context) { }
}
