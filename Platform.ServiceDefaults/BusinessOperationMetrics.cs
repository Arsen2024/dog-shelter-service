using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Platform.ServiceDefaults;

public abstract class BusinessOperationMetrics
{
    private readonly Histogram<double> _duration;
    private long _inFlight;

    protected BusinessOperationMetrics(IMeterFactory factory, string meterName, string prefix)
    {
        Meter = factory.Create(meterName);
        _duration = Meter.CreateHistogram<double>($"{prefix}.operation.duration", "ms",
            "Elapsed time of completed business operations, including failures.");
        Meter.CreateObservableGauge($"{prefix}.operations.inflight", () => Interlocked.Read(ref _inFlight),
            description: "Business operations currently in progress.");
    }

    protected Meter Meter { get; }

    public async Task<T> MeasureAsync<T>(string operation, Func<Task<T>> action)
    {
        var started = Stopwatch.GetTimestamp();
        var result = "failure";
        Interlocked.Increment(ref _inFlight);
        try
        {
            var value = await action();
            result = "success";
            return value;
        }
        catch (OperationCanceledException)
        {
            result = "cancelled";
            throw;
        }
        finally
        {
            Interlocked.Decrement(ref _inFlight);
            _duration.Record(Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                new KeyValuePair<string, object?>("operation", operation),
                new KeyValuePair<string, object?>("result", result));
        }
    }

    public Task MeasureAsync(string operation, Func<Task> action) =>
        MeasureAsync(operation, async () =>
        {
            await action();
            return true;
        });
}
