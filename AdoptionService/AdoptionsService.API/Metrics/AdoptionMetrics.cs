using System.Diagnostics.Metrics;
using AdoptionsService.Domain.Enums;
using Platform.ServiceDefaults;

namespace AdoptionsService.API.Metrics;

public sealed class AdoptionMetrics : BusinessOperationMetrics
{
    private readonly Counter<long> _created;
    private readonly Counter<long> _statusChanges;

    public AdoptionMetrics(IMeterFactory factory) : base(factory, "AdoptionsService.Api", "adoptions")
    {
        _created = Meter.CreateCounter<long>("adoptions.created");
        _statusChanges = Meter.CreateCounter<long>("adoptions.status.changed");
    }

    public void ApplicationCreated(string status) => _created.Add(1, StatusTag(status));
    public void StatusChanged(string status) => _statusChanges.Add(1, StatusTag(status));

    private static KeyValuePair<string, object?> StatusTag(string status) =>
        new("application.status", ApplicationStatuses.All.FirstOrDefault(value =>
            string.Equals(value, status, StringComparison.OrdinalIgnoreCase)) ?? "other");
}
