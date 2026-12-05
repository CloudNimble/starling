using Microsoft.AspNetCore.Components.Server.Circuits;

namespace CircuitPrototype;

/// <summary>
/// Records circuit open/close and inbound UI activity so the driver can prove a SignalR circuit exists.
/// </summary>
public sealed class TrackingCircuitHandler : CircuitHandler
{

    private readonly CircuitProbe probe;

    public TrackingCircuitHandler(CircuitProbe probe)
    {
        this.probe = probe;
    }

    public override Func<CircuitInboundActivityContext, Task> CreateInboundActivityHandler(
        Func<CircuitInboundActivityContext, Task> next)
    {
        return async context =>
        {
            Interlocked.Increment(ref probe.InboundActivities);
            await next(context).ConfigureAwait(false);
        };
    }

    public override Task OnCircuitClosedAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        probe.ClosedIds.Add(circuit.Id);
        Console.WriteLine($"CIRCUIT CLOSED {circuit.Id}");
        return Task.CompletedTask;
    }

    public override Task OnCircuitOpenedAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        probe.OpenedIds.Add(circuit.Id);
        Console.WriteLine($"CIRCUIT OPENED {circuit.Id}");
        return Task.CompletedTask;
    }

}
