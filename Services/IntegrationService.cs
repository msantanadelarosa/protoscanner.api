using System.Text.Json;
using System.Text.Json.Serialization;
using ProtoScanner.Api.Data;
using ProtoScanner.Api.Domain;

namespace ProtoScanner.Api.Services;

public class IntegrationService(AppDbContext db)
{
    private static readonly JsonSerializerOptions EventJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    public void Queue(string eventType, object data)
    {
        var eventId = Guid.NewGuid();
        db.IntegrationOutbox.Add(new IntegrationOutbox
        {
            EventId = eventId,
            EventType = eventType,
            PayloadJson = JsonSerializer.Serialize(new
            {
                eventId,
                schemaVersion = 1,
                occurredAt = DateTime.UtcNow,
                source = "ProtoScanner",
                data
            }, EventJsonOptions)
        });
    }

    public void Audit(Guid? userId, string actor, string table, object id, string action, string description, object? metadata = null)
    {
        db.AuditLogs.Add(new AuditLog
        {
            UserId = userId,
            ActorName = actor,
            TableName = table,
            RecordId = id.ToString(),
            Action = action,
            Description = description,
            MetadataJson = metadata is null ? "{}" : JsonSerializer.Serialize(metadata, EventJsonOptions)
        });
    }
}
