using System.Diagnostics.Metrics;

namespace RDCore.Web.Machines;

// the metrics of a host's machines, on a meter of the host's factory, which disposes it with the host. A reading takes no lock a request holds for long, and a
// disposed pool or registry reads as any other.
internal static class RDWebMetrics
{
    public const string MeterName = "RDCore.Web";

    public static void Register(IMeterFactory meters, RDWebMachinePool pool, RDWebKeptMachines kept)
    {
        var meter = meters.Create(MeterName);
        meter.CreateObservableGauge("rdcore.web.pool.machines", () => pool.Size);
        meter.CreateObservableGauge("rdcore.web.kept.machines", () => kept.Count);
        meter.CreateObservableCounter("rdcore.web.pool.abandoned", () => pool.Abandoned);
        meter.CreateObservableCounter("rdcore.web.pool.failed", () => pool.Failed);
    }
}
