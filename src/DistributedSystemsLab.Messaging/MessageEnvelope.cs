namespace DistributedSystemsLab.Messaging;

public interface IOperationMessage
{
    Guid OrderId { get; }
    Guid OperationId { get; }
}

public sealed record StockItemMessage(string Sku, int Quantity);
public sealed record ReserveStockMessage(Guid OrderId, Guid OperationId, IReadOnlyList<StockItemMessage> Items) : IOperationMessage;
public sealed record AuthorizePaymentMessage(Guid OrderId, Guid OperationId, long AmountMinor, string Currency) : IOperationMessage;
public sealed record OperationReferenceMessage(Guid OrderId, Guid OperationId) : IOperationMessage;
public sealed record OperationResultMessage(Guid OrderId, Guid OperationId, string Outcome) : IOperationMessage;

public sealed partial record MessageEnvelope(
    Guid Id,
    string Type,
    string Source,
    Guid Subject,
    DateTimeOffset Time,
    [property: JsonPropertyName("correlationid")] Guid CorrelationId,
    [property: JsonPropertyName("causationid")] Guid? CausationId,
    [property: JsonPropertyName("traceparent")] string? TraceParent,
    [property: JsonPropertyName("tracestate")] string? TraceState,
    JsonElement Data)
{
    internal const string ContentType = "application/cloudevents+json";
    internal static JsonSerializerOptions JsonOptions { get; } = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    [JsonRequired]
    [JsonPropertyName("specversion")]
    public string SpecVersion { get; init; } = "1.0";

    [JsonRequired]
    [JsonPropertyName("datacontenttype")]
    public string DataContentType { get; init; } = "application/json";

    public T Read<T>() where T : class, IOperationMessage
    {
        var payload = Data.Deserialize<T>(JsonOptions);
        if (payload is null || payload.OrderId != Subject || payload.OperationId == Guid.Empty)
        {
            throw new InvalidMessageException("The business identity does not match the envelope.");
        }

        return payload;
    }

    internal static MessageEnvelope Create(OutboundMessage message, MessageRoute route)
    {
        using var document = JsonDocument.Parse(message.Payload);
        // ETAP 3 stored this command before the versioned transport existed.
        var data = route.Name == MessageRoutes.ReserveStock
            ? JsonSerializer.SerializeToElement(document.RootElement.Deserialize<ReserveStockMessage>(JsonOptions), JsonOptions)
            : document.RootElement.Clone();
        return new MessageEnvelope(message.Id, route.Type, MessageRoutes.Source(route.Producer),
            message.OrderId, message.OccurredAt, message.OrderId, message.CausationId, message.TraceParent, message.TraceState, data);
    }

    internal static string? FilterTraceState(string? state)
    {
        if (state is null || state.Length is < 1 or > 512 || state.Any(character => character is < ' ' or > '~'))
        {
            return null;
        }

        var members = state.Split(',', StringSplitOptions.TrimEntries);
        if (members.Length > 32)
        {
            return null;
        }

        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var member in members)
        {
            var separator = member.IndexOf('=');
            if (separator <= 0)
            {
                return null;
            }

            var key = member[..separator].TrimEnd();
            var value = member[(separator + 1)..].Trim();
            if (!TraceStateKey().IsMatch(key) || !keys.Add(key) || value.Length is < 1 or > 256 || value.Contains('='))
            {
                return null;
            }
        }

        return state;
    }

    [GeneratedRegex(@"\A(?:[a-z][a-z0-9_*/-]{0,255}|[a-z0-9][a-z0-9_*/-]{0,240}@[a-z][a-z0-9_*/-]{0,13})\z",
        RegexOptions.CultureInvariant)]
    private static partial Regex TraceStateKey();
}

public sealed class InvalidMessageException(string message) : Exception(message)
{
}
