using System.Diagnostics;
using System.Text;
using DogsService.Infrastructure.DbContext;
using Microsoft.EntityFrameworkCore;
using Platform.EventBus;

namespace DogsService.API.IntegrationEvents;

internal sealed class CatalogOutboxDispatcher(
    IServiceScopeFactory scopes, IEventPublisher publisher, ILogger<CatalogOutboxDispatcher> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(750));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await DispatchBatchAsync(stoppingToken);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(exception, "Catalog outbox remains pending and will be retried");
                await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
            }
        }
    }

    private async Task DispatchBatchAsync(CancellationToken stoppingToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var rows = await db.CatalogOutbox.OrderBy(row => row.Id).Take(20).ToListAsync(stoppingToken);

        foreach (var row in rows)
        {
            var message = CatalogEventCodec.Deserialize(row.EventType, Encoding.UTF8.GetBytes(row.Payload))
                with { CatalogVersion = row.Id };
            ActivityContext.TryParse(row.TraceParent, row.TraceState, isRemote: false, out var parent);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(8));
            try
            {
                await publisher.PublishAsync(message, parent, timeout.Token);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(exception, "Outbox will retry {EventType} {EventId} for dog {DogId}, correlation {CorrelationId}",
                    row.EventType, message.EventId, message.Dog.Id, message.CorrelationId);
                throw;
            }

            db.CatalogOutbox.Remove(row);
            await db.SaveChangesAsync(stoppingToken);
        }
    }
}
