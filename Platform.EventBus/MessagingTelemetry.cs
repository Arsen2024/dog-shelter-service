using System.Diagnostics;
using System.Text;
using OpenTelemetry.Context.Propagation;

namespace Platform.EventBus;

internal static class MessagingTelemetry
{
    internal const string CorrelationHeader = "x-correlation-id";
    private static readonly TraceContextPropagator Propagator = new();
    internal static readonly ActivitySource Source = new("Platform.Messaging");

    internal static Activity? Start(string operation, ActivityKind kind, ActivityContext parent,
        string destination, string? messageId)
    {
        var activity = Source.StartActivity(operation, kind, parent);
        activity?.SetTag("messaging.system", "rabbitmq");
        activity?.SetTag("messaging.destination.name", destination);
        activity?.SetTag("messaging.operation.type", kind == ActivityKind.Producer ? "send" : "process");
        activity?.SetTag("messaging.message.id", messageId);
        return activity;
    }

    internal static void Inject(ActivityContext context, IDictionary<string, object?> headers) =>
        Propagator.Inject(new PropagationContext(context, default), headers,
            (carrier, key, value) => carrier[key] = Encoding.UTF8.GetBytes(value));

    internal static ActivityContext Extract(IDictionary<string, object?>? headers) =>
        Propagator.Extract(default, headers, (carrier, key) => ReadHeader(carrier, key) is { } value
            ? [value]
            : Array.Empty<string>()).ActivityContext;

    internal static string? ReadHeader(IDictionary<string, object?>? headers, string key) =>
        headers?.TryGetValue(key, out var value) is true
            ? value switch { byte[] bytes => Encoding.UTF8.GetString(bytes), string text => text, _ => null }
            : null;
}
