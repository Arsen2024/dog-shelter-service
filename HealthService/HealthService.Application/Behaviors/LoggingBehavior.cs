using MediatR;
using Microsoft.Extensions.Logging;

namespace HealthService.Application.Behaviors;

/// <summary>Логує запит до виклику обробника й відповідь після нього. Якщо обробник не виконувався — рядка «Handled» немає.</summary>
public class LoggingBehavior<TRequest, TResponse>(ILogger<LoggingBehavior<TRequest, TResponse>> logger)
    : IPipelineBehavior<TRequest, TResponse> where TRequest : notnull
{
    public async Task<TResponse> Handle(
        TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        var requestName = typeof(TRequest).Name;

        logger.LogInformation("Handling {Request}", requestName);

        var response = await next();

        logger.LogInformation("Handled {Request} with response type {ResponseType}",
            requestName, typeof(TResponse).Name);

        return response;
    }
}
