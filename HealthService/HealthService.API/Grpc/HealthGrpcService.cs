using DogShelter.Grpc.Health;
using Grpc.Core;
using HealthService.API.Metrics;
using HealthService.Application.Exceptions;
using HealthService.Application.Queries;
using HealthService.Domain.Exceptions;
using MediatR;

namespace HealthService.API.Grpc;

public sealed class HealthGrpcService(ISender sender, MedicalMetrics metrics) : DogHealth.DogHealthBase
{
    public override async Task<MedicalSummary> GetMedicalSummary(
        GetMedicalSummaryRequest request, ServerCallContext context)
    {
        if (!Guid.TryParse(request.DogId, out var id) || id == Guid.Empty)
            throw new RpcException(new Status(StatusCode.InvalidArgument, "Dog ID must be a non-empty UUID."));

        try
        {
            var record = await metrics.ReadRecordAsync("read-summary",
                () => sender.Send(new GetMedicalRecordByDogIdQuery(id), context.CancellationToken));
            var reply = new MedicalSummary();
            if (record.BloodType is { } bloodType)
                reply.BloodType = bloodType;

            reply.Allergies.AddRange(record.Allergies.Select(allergy => new KnownAllergy
            {
                Substance = allergy.Substance,
                Severity = allergy.Severity.ToString()
            }));
            return reply;
        }
        catch (NotFoundException)
        {
            throw new RpcException(new Status(StatusCode.NotFound, "The medical record was not found."));
        }
        catch (ServiceUnavailableException)
        {
            throw new RpcException(new Status(StatusCode.Unavailable, "The health database is unavailable."));
        }
    }
}
