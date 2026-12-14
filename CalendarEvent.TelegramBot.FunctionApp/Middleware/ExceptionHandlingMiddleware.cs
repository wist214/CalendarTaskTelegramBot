using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Middleware;
using Microsoft.Extensions.Logging;

namespace CalendarEvent.TelegramBot.FunctionApp.Middleware;

/// <summary>
/// Middleware for handling unhandled exceptions in Azure Functions.
/// Provides detailed error logging for Application Insights.
/// </summary>
public class ExceptionHandlingMiddleware : IFunctionsWorkerMiddleware
{
    private readonly ILogger<ExceptionHandlingMiddleware> _logger;

    public ExceptionHandlingMiddleware(ILogger<ExceptionHandlingMiddleware> logger)
    {
        _logger = logger;
    }

    public async Task Invoke(FunctionContext context, FunctionExecutionDelegate next)
    {
        try
        {
            await next(context);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, 
                "Unhandled exception in function {FunctionName}. " +
                "InvocationId: {InvocationId}, " +
                "ExceptionType: {ExceptionType}, " +
                "Message: {ExceptionMessage}, " +
                "StackTrace: {StackTrace}",
                context.FunctionDefinition.Name,
                context.InvocationId,
                ex.GetType().FullName,
                ex.Message,
                ex.StackTrace);

            // Log inner exceptions if present
            var innerException = ex.InnerException;
            var depth = 1;
            while (innerException != null)
            {
                _logger.LogError(innerException,
                    "Inner exception (depth {Depth}) in function {FunctionName}. " +
                    "ExceptionType: {ExceptionType}, " +
                    "Message: {ExceptionMessage}",
                    depth,
                    context.FunctionDefinition.Name,
                    innerException.GetType().FullName,
                    innerException.Message);
                
                innerException = innerException.InnerException;
                depth++;
            }

            // Re-throw to maintain the original behavior
            throw;
        }
    }
}
