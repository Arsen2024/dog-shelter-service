using System.Diagnostics;
using Grpc.Core;
using Grpc.Core.Interceptors;
using Microsoft.Extensions.Logging;

namespace Platform.ServiceDefaults;

public sealed class GrpcRequestInterceptor(ILogger<GrpcRequestInterceptor> logger) : Interceptor
{
    public override async Task<TResponse> UnaryServerHandler<TRequest, TResponse>(
        TRequest request, ServerCallContext context, UnaryServerMethod<TRequest, TResponse> continuation)
    {
        var started = Stopwatch.GetTimestamp();
        var parts = context.Method.TrimStart('/').Split('/', 2);
        var activity = Activity.Current;
        activity?.SetTag("rpc.system", "grpc");
        activity?.SetTag("rpc.service", parts[0]);
        activity?.SetTag("rpc.method", parts[1]);
        var status = StatusCode.OK;

        try
        {
            var response = await continuation(request, context);
            status = context.Status.StatusCode;
            return response;
        }
        catch (RpcException exception)
        {
            status = exception.StatusCode;
            throw;
        }
        catch (OperationCanceledException) when (context.CancellationToken.IsCancellationRequested)
        {
            status = DateTime.UtcNow >= context.Deadline ? StatusCode.DeadlineExceeded : StatusCode.Cancelled;
            throw new RpcException(new Status(status, "The RPC was cancelled."));
        }
        catch
        {
            status = StatusCode.Unknown;
            throw;
        }
        finally
        {
            activity?.SetTag("rpc.grpc.status_code", (int)status);
            if (status != StatusCode.OK)
                activity?.SetStatus(ActivityStatusCode.Error);

            logger.Log(status == StatusCode.OK ? LogLevel.Information : LogLevel.Warning,
                "gRPC {RpcMethod} from {Peer} returned {GrpcStatus} in {ElapsedMs:F2} ms",
                context.Method, context.Peer, status, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }
    }
}
