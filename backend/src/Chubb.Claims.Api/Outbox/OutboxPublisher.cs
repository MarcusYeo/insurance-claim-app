using System.Text.Json;
using Chubb.Claims.Api.Auth;
using Chubb.Claims.Api.Data;
using Chubb.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Chubb.Claims.Api.Outbox;

public sealed class OutboxPublisher(
    IServiceScopeFactory scopeFactory,
    IEventPublisher publisher,
    IOptions<OutboxOptions> options,
    TimeProvider timeProvider,
    ILogger<OutboxPublisher> logger)
{
    private readonly OutboxOptions _options = options.Value;

    /// <summary>
    /// Publishes one batch of due outbox rows. Rows are marked published only after the broker acknowledges them.
    /// Failed batches are backed off with exponential delay for a later retry.
    /// </summary>
    public async Task<int> PublishPendingAsync(CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ClaimsDbContext>();
        var now = timeProvider.GetUtcNow();

        var pending = await db.OutboxEvents
            .Where(e => e.PublishedAt == null && e.NextAttemptAt <= now)
            .OrderBy(e => e.Sequence)
            .Take(_options.BatchSize)
            .ToListAsync(ct);

        var published = 0;
        for (var i = 0; i < pending.Count; i++)
        {
            var outboxEvent = pending[i];
            try
            {
                var payload = JsonSerializer.Deserialize<ClaimEventPayload>(outboxEvent.Payload, ClaimEventJson.Options)
                              ?? throw new InvalidOperationException("Outbox payload could not be deserialized.");
                await publisher.PublishAsync(payload, payload.ClaimId.ToString(), ct);

                outboxEvent.Attempts++;
                outboxEvent.PublishedAt = timeProvider.GetUtcNow();
                outboxEvent.LastError = null;
                await db.SaveChangesAsync(ct);
                published++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                var failedAt = timeProvider.GetUtcNow();
                var baseAttempts = Math.Max(1, outboxEvent.Attempts + 1);
                var delaySeconds = Math.Min(_options.MaxRetryDelaySeconds, Math.Pow(2, Math.Min(baseAttempts, 5)));
                var nextAttempt = failedAt.AddSeconds(delaySeconds);

                // Back off the whole remaining batch: a publish failure usually means the broker is unavailable.
                for (var j = i; j < pending.Count; j++)
                {
                    pending[j].Attempts++;
                    pending[j].LastError = Truncate(ex.Message, 2000);
                    pending[j].NextAttemptAt = nextAttempt;
                }

                await db.SaveChangesAsync(CancellationToken.None);
                logger.LogWarning(ex,
                    "Outbox publish failed at sequence {Sequence} ({EventType}); retrying in {Delay}s",
                    outboxEvent.Sequence, outboxEvent.EventType, delaySeconds);
                break;
            }
        }

        return published;
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];
}

public sealed class OutboxPublisherHostedService(
    OutboxPublisher publisher,
    IEventPublisher eventPublisher,
    IOptions<OutboxOptions> options,
    ILogger<OutboxPublisherHostedService> logger) : BackgroundService
{
    private readonly OutboxOptions _options = options.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled)
        {
            logger.LogInformation("Outbox publisher is disabled by configuration.");
            return;
        }

        var topicReady = false;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (!topicReady)
                {
                    await eventPublisher.EnsureTopicAsync(stoppingToken);
                    topicReady = true;
                }

                var count = await publisher.PublishPendingAsync(stoppingToken);
                if (count > 0)
                {
                    logger.LogInformation("Published {Count} outbox event(s) to Kafka", count);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Outbox publisher cycle failed; will retry");
            }

            try
            {
                await Task.Delay(Math.Max(200, _options.PollIntervalMs), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}
