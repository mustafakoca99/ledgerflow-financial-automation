using System.Text.Json;

namespace LedgerFlow.Shared.Outbox;

public interface IOutboxWriter
{
    void Enqueue(string eventType, object payload, string? correlationId = null);
}

public interface IIntegrationEventHandler
{
    string EventType { get; }
    Task HandleAsync(string payloadJson, string? correlationId, CancellationToken ct = default);
}

public static class OutboxSerializer
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false
    };

    public static string Serialize(object payload) => JsonSerializer.Serialize(payload, Options);

    public static T? Deserialize<T>(string json) => JsonSerializer.Deserialize<T>(json, Options);
}
