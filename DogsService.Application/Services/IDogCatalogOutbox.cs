using DogsService.Domain.Entities;

namespace DogsService.Application.Services;

public enum DogCatalogChange
{
    Registered,
    Renamed,
    WeightChanged,
    StatusChanged
}

public interface IDogCatalogOutbox
{
    void Enqueue(DogEntity dog, DogCatalogChange change);
}
