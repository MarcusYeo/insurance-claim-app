using System.Text.Json;
using Chubb.Claims.Api.Auth;
using Chubb.Contracts;
using Confluent.Kafka;
using Confluent.Kafka.Admin;
using Microsoft.Extensions.Options;

namespace Chubb.Claims.Api.Outbox;

public interface IEventPublisher
{
    Task EnsureTopicAsync(CancellationToken ct);
    Task PublishAsync(ClaimEventPayload payload, string key, CancellationToken ct);
}

public sealed class KafkaEventPublisher : IEventPublisher, IDisposable
{
    private readonly KafkaOptions _options;
    private readonly IProducer<string, string> _producer;
    private readonly ILogger<KafkaEventPublisher> _logger;

    public KafkaEventPublisher(IOptions<KafkaOptions> options, ILogger<KafkaEventPublisher> logger)
    {
        _options = options.Value;
        _logger = logger;
        var config = new ProducerConfig
        {
            BootstrapServers = _options.BootstrapServers,
            ClientId = _options.ClientId,
            Acks = Acks.All,
            EnableIdempotence = true,
            MessageTimeoutMs = 5000,
            SocketTimeoutMs = 5000,
            LingerMs = 5
        };
        _producer = new ProducerBuilder<string, string>(config).Build();
    }

    public async Task EnsureTopicAsync(CancellationToken ct)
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
            });
            _logger.LogInformation("Created Kafka topic {Topic}", _options.Topic);
        }
        catch (CreateTopicsException ex) when (ex.Results.All(r => r.Error.Code == ErrorCode.TopicAlreadyExists))
        {
            _logger.LogInformation("Kafka topic {Topic} already exists", _options.Topic);
        }
    }

    public async Task PublishAsync(ClaimEventPayload payload, string key, CancellationToken ct)
    {
        var json = JsonSerializer.Serialize(payload, ClaimEventJson.Options);
        var message = new Message<string, string> { Key = key, Value = json };
        var result = await _producer.ProduceAsync(_options.Topic, message, ct);
        if (result.Status == PersistenceStatus.NotPersisted)
        {
            throw new InvalidOperationException(
                $"Kafka did not acknowledge event {payload.EventId} ({payload.EventType}).");
        }
    }

    public void Dispose() => _producer.Dispose();
}
