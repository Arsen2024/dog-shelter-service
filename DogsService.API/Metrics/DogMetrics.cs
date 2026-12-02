using System.Diagnostics.Metrics;
using DogsService.Application.DTOs;
using DogsService.Domain.Enums;
using Platform.ServiceDefaults;

namespace DogsService.API.Metrics;

public sealed class DogMetrics : BusinessOperationMetrics
{
    private readonly Counter<long> _cardsRead;
    private readonly Counter<long> _dogsCreated;
    private readonly Counter<long> _weightsUpdated;

    public DogMetrics(IMeterFactory factory) : base(factory, "DogsService.Api", "dogs")
    {
        _cardsRead = Meter.CreateCounter<long>("dogs.card.reads");
        _dogsCreated = Meter.CreateCounter<long>("dogs.created");
        _weightsUpdated = Meter.CreateCounter<long>("dogs.weight.updated");
    }

    public Task<DogDetailsDto> ReadCardAsync(Func<Task<DogDetailsDto>> read) =>
        MeasureAsync("read-card", async () =>
        {
            var dog = await read();
            _cardsRead.Add(1, new KeyValuePair<string, object?>("dog.status",
                Enum.TryParse<DogStatus>(dog.Status, out var status) && Enum.IsDefined(status) ? status.ToString() : "other"));
            return dog;
        });

    public void DogCreated() => _dogsCreated.Add(1);
    public void WeightUpdated() => _weightsUpdated.Add(1);
}
