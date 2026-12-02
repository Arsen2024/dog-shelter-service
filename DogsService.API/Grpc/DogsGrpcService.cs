using DogShelter.Grpc.Dogs;
using DogsService.API.Metrics;
using DogsService.Application.DTOs;
using DogsService.Application.Services;
using DogsService.Domain.Exceptions;
using Grpc.Core;

namespace DogsService.API.Grpc;

public sealed class DogsGrpcService(IDogService dogs, DogMetrics metrics) : DogCatalog.DogCatalogBase
{
    public override Task<Dog> GetDog(GetDogRequest request, ServerCallContext context) =>
        ReadAsync(ParseId(request.DogId), context.CancellationToken);

    public override async Task<GetDogsByIdsReply> GetDogsByIds(
        GetDogsByIdsRequest request, ServerCallContext context)
    {
        if (request.DogIds.Count is < 1 or > 100)
            throw new RpcException(new Status(StatusCode.InvalidArgument, "Provide between 1 and 100 dog IDs."));

        var ids = request.DogIds.Select(ParseId).ToArray();
        var reply = new GetDogsByIdsReply();
        foreach (var id in ids)
            reply.Dogs.Add(await ReadAsync(id, context.CancellationToken));

        return reply;
    }

    private async Task<Dog> ReadAsync(Guid id, CancellationToken cancellationToken)
    {
        try
        {
            return ToMessage(await metrics.ReadCardAsync(() => dogs.GetByIdAsync(id, cancellationToken)));
        }
        catch (EntityNotFoundException)
        {
            throw new RpcException(new Status(StatusCode.NotFound, "The dog was not found."));
        }
    }

    private static Guid ParseId(string value) =>
        Guid.TryParse(value, out var id) && id != Guid.Empty
            ? id
            : throw new RpcException(new Status(StatusCode.InvalidArgument, "Dog ID must be a non-empty UUID."));

    private static Dog ToMessage(DogDetailsDto dto)
    {
        var message = new Dog
        {
            DogId = dto.Id.ToString(),
            Name = dto.Name,
            Status = dto.Status,
            WeightHundredthsKg = decimal.ToInt64(dto.Weight * 100)
        };
        if (dto.BreedName is { } breedName)
            message.BreedName = breedName;

        return message;
    }
}
