using System.Net;
using System.Text.Json;
using EcomAPI.Api.DTOs;

namespace EcomAPI.Api.Middleware;

public abstract class AppException : Exception
{
    public HttpStatusCode StatusCode { get; }
    public string Code { get; }

    protected AppException(HttpStatusCode statusCode, string code, string message) : base(message)
    {
        StatusCode = statusCode;
        Code = code;
    }
}

public class BadRequestException : AppException
{
    public BadRequestException(string code, string message) : base(HttpStatusCode.BadRequest, code, message) { }
}

public class UnauthorizedException : AppException
{
    public UnauthorizedException(string code, string message) : base(HttpStatusCode.Unauthorized, code, message) { }
}

public class ForbiddenException : AppException
{
    public ForbiddenException(string code, string message) : base(HttpStatusCode.Forbidden, code, message) { }
}

public class NotFoundException : AppException
{
    public NotFoundException(string code, string message) : base(HttpStatusCode.NotFound, code, message) { }
}

public class ConflictException : AppException
{
    public ConflictException(string code, string message) : base(HttpStatusCode.Conflict, code, message) { }
}

public class ExceptionHandlingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<ExceptionHandlingMiddleware> _logger;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public ExceptionHandlingMiddleware(RequestDelegate next, ILogger<ExceptionHandlingMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (AppException ex)
        {
            context.Response.StatusCode = (int)ex.StatusCode;
            context.Response.ContentType = "application/json";

            var payload = new ApiResponse<object>(
                Success: false,
                Data: null,
                Error: new ApiError(ex.Code, ex.Message, context.TraceIdentifier));

            await context.Response.WriteAsync(JsonSerializer.Serialize(payload, JsonOptions));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unhandled exception while processing {Method} {Path}", context.Request.Method, context.Request.Path);
            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
            context.Response.ContentType = "application/json";

            var payload = new ApiResponse<object>(
                Success: false,
                Data: null,
                Error: new ApiError("INTERNAL_SERVER_ERROR", "An unexpected error occurred.", context.TraceIdentifier));

            await context.Response.WriteAsync(JsonSerializer.Serialize(payload, JsonOptions));
        }
    }
}
