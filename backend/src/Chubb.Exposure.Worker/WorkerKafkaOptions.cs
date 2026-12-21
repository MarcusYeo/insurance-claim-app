using Chubb.Contracts;

namespace Chubb.Exposure.Worker;

public sealed class WorkerKafkaOptions
{
    public const string SectionName = "Kafka";

    public string BootstrapServers { get; set; } = "localhost:9092";
    public string Topic { get; set; } = "claim-events";
    public string GroupId { get; set; } = "chubb-exposure-worker";
    public string ClientId { get; set; } = "chubb-exposure-worker";
}
