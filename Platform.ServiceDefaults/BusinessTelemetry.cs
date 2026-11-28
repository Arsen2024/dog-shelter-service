using System.Diagnostics;

namespace Platform.ServiceDefaults;

public static class BusinessTelemetry
{
    public static ActivitySource Source { get; } = new("DogShelter.Business");
}
