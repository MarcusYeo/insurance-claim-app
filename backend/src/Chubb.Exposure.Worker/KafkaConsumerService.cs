using System.Text.Json;
using Chubb.Contracts;
using Confluent.Kafka;
using Confluent.Kafka.Admin;
using Microsoft.Extensions.Options;

namespace Chubb.Exposure.Worker;

public sealed class KafkaConsumerService(
    IServiceScopeFactory scopeFactory,
    IOptions<WorkerKafkaOptions> options,
    ILogger<KafkaConsumerService> logger) : BackgroundService
{
    private readonly WorkerKafkaOptions _options = options.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ConsumeLoopAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Kafka consumer loop stopped; retrying in 3 seconds");
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }

    private async Task ConsumeLoopAsync(CancellationToken stoppingToken)
    {
        await EnsureTopicAsync(stoppingToken);

        var config = new ConsumerConfig
        {
            BootstrapServers = _options.BootstrapServers,
            GroupId = _options.GroupId,
            ClientId = _options.ClientId,
            AutoOffsetReset = AutoOffsetReset.Earliest,
            EnableAutoCommit = false,
            EnableAutoOffsetStore = false,
            SessionTimeoutMs = 10000,
            MaxPollIntervalMs = 300000
        };

        using var consumer = new ConsumerBuilder<string, string>(config).Build();
        consumer.Subscribe(_options.Topic);
        logger.LogInformation("Exposure Worker consuming topic {Topic} from {Brokers}", _options.Topic, _options.BootstrapServers);

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                ConsumeResult<string, string>? result;
                try
                {
                    result = consumer.Consume(TimeSpan.FromMilliseconds(500));
                }
                catch (ConsumeException ex)
                {
                    logger.LogWarning(ex, "Kafka consume error");
                    await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
                    continue;
                }

                if (result?.Message?.Value is null)
                {
                    continue;
                }

                ClaimEventPayload? payload;
                try
                {
                    payload = JsonSerializer.Deserialize<ClaimEventPayload>(result.Message.Value, ClaimEventJson.Options);
                    if (payload is null || payload.EventId == Guid.Empty || payload.ClaimId == Guid.Empty)
                    {
                        throw new JsonException("Event payload is missing identifiers.");
                    }
                }
                catch (Exception ex) when (ex is JsonException or NotSupportedException)
                {
                    logger.LogError(ex, "Discarding malformed claim event at {Offset}", result.TopicPartitionOffset);
                    consumer.Commit(result);
                    continue;
                }

                var handled = false;
                while (!handled && !stoppingToken.IsCancellationRequested)
                {
                    try
                    {
                        await using var scope = scopeFactory.CreateAsyncScope();
                        var processor = scope.ServiceProvider.GetRequiredService<ExposureProcessor>();
                        await processor.ProcessAsync(payload, stoppingToken);
                        consumer.Commit(result);
                        handled = true;
                    }
                    catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                    {
                        break;
                    }
                    catch (InvalidClaimEventException ex)
                    {
                        logger.LogError(ex,
                            "Discarding invalid claim event {EventId} ({EventType}) at {Offset}",
                            payload.EventId, payload.EventType, result.TopicPartitionOffset);
                        consumer.Commit(result);
                        handled = true;
                    }
                    catch (Exception ex)
                    {
                        logger.LogError(ex, "Failed to project event {EventId} ({EventType}); retrying", payload.EventId, payload.EventType);
                        await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
                    }
                }
            }
        }
        finally
        {
            consumer.Close();
        }
    }

    private async Task EnsureTopicAsync(CancellationToken ct)
    {
        using var admin = new AdminClientBuilder(new AdminClientConfig
        {
            BootstrapServers = _options.BootstrapServers,
            ClientId = $"{_options.ClientId}-admin"
        }).Build();

        try
        {
            await admin.CreateTopicsAsync(new[]
            {
                new TopicSpecification
                {
                    Name = _options.Topic,
                    NumPartitions = 1,
                    ReplicationFactor = 1
                }
            }, new CreateTopicsOptions { RequestTimeout = TimeSpan.FromSeconds(5) });
            logger.LogInformation("Created Kafka topic {Topic}", _options.Topic);
        }
        catch (CreateTopicsException ex) when (ex.Results.All(r => r.Error.Code == ErrorCode.TopicAlreadyExists))
        {
            // Already provisioned, either by the API publisher or an earlier worker start.
        }

        await Task.CompletedTask;
    }
}
