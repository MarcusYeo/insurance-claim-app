namespace Chubb.Exposure.Worker;

/// <summary>
/// Raised when a claim event is structurally valid JSON but cannot ever be projected
/// (for example an unsupported currency or negative financial values). The consumer
/// discards these poison messages instead of retrying them forever.
/// </summary>
public sealed class InvalidClaimEventException(string message) : Exception(message);
