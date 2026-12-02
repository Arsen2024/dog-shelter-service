using AdoptionsService.API.Metrics;
using AdoptionsService.Application.Services;
using AdoptionsService.Domain.Exceptions;
using DogShelter.Grpc.Adoptions;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using ApplicationMessage = DogShelter.Grpc.Adoptions.Application;

namespace AdoptionsService.API.Grpc;

public sealed class AdoptionsGrpcService(IApplicationService applications, AdoptionMetrics metrics) : Adoptions.AdoptionsBase
{
    public override async Task<ApplicationMessage> GetApplication(GetApplicationRequest request, ServerCallContext context)
    {
        if (!Guid.TryParse(request.ApplicationId, out var id) || id == Guid.Empty)
            throw new RpcException(new Status(StatusCode.InvalidArgument, "Application ID must be a non-empty UUID."));

        try
        {
            var application = await metrics.MeasureAsync("read-card",
                () => applications.GetByIdAsync(id, context.CancellationToken));
            var reply = new ApplicationMessage
            {
                ApplicationId = application.Id.ToString(),
                Status = application.Status,
                SubmittedAt = Timestamp.FromDateTime(DateTime.SpecifyKind(application.SubmittedAt, DateTimeKind.Utc))
            };
            reply.Dogs.AddRange(application.Dogs.Select(dog => new DogAtSubmission
            {
                DogId = dog.DogId.ToString(),
                DogName = dog.DogName,
                Priority = dog.Priority
            }));
            return reply;
        }
        catch (NotFoundException)
        {
            throw new RpcException(new Status(StatusCode.NotFound, "The application was not found."));
        }
    }
}
