namespace Chubb.Claims.Api.Auth;

public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    public string Issuer { get; set; } = "Chubb.Claims.Api";
    public string Audience { get; set; } = "Chubb.Claims.Client";
    public string SigningKey { get; set; } = string.Empty;
    public int ExpiryMinutes { get; set; } = 480;
}

public sealed class KafkaOptions
{
    public const string SectionName = "Kafka";

    public string BootstrapServers { get; set; } = "localhost:9092";
    public string Topic { get; set; } = "claim-events";
    public string ClientId { get; set; } = "chubb-claims-api";
}

public sealed class OutboxOptions
{
    public const string SectionName = "Outbox";

    public bool Enabled { get; set; } = true;
    public int PollIntervalMs { get; set; } = 1000;
    public int BatchSize { get; set; } = 25;
    public int MaxRetryDelaySeconds { get; set; } = 30;
}

public sealed class StorageOptions
{
    public const string SectionName = "Storage";

    public string RootPath { get; set; } = "App_Data/uploads";
    public long MaxFileSizeBytes { get; set; } = 10 * 1024 * 1024;
}

public sealed class AuthorizationOptions
{
    public const string SectionName = "Authorization";

    /// <summary>Absolute MYR ceiling for manager approvals, including overrides.</summary>
    public decimal ManagerApprovalLimitMyr { get; set; } = 1_000_000m;
}
