using System.Diagnostics.Metrics;
using HealthService.Application.DTOs;
using Platform.ServiceDefaults;

namespace HealthService.API.Metrics;

public sealed class MedicalMetrics : BusinessOperationMetrics
{
    private readonly Counter<long> _reads;
    private readonly Counter<long> _created;

    public MedicalMetrics(IMeterFactory factory) : base(factory, "HealthService.Api", "medical")
    {
        _reads = Meter.CreateCounter<long>("medical.records.read");
        _created = Meter.CreateCounter<long>("medical.records.created");
    }

    public Task<MedicalRecordDto> ReadRecordAsync(string operation, Func<Task<MedicalRecordDto>> read) =>
        MeasureAsync(operation, async () =>
        {
            var record = await read();
            _reads.Add(1, new KeyValuePair<string, object?>("operation", operation));
            return record;
        });

    public void RecordCreated() => _created.Add(1);
}
