using PCDoctorPro.Core.Enums;

namespace PCDoctorPro.Worker.Jobs;

/// <summary>Shared knowledge of which benchmark kinds can run in the worker process.</summary>
public static class WorkerKinds
{
    public static bool IsSupported(TestKind kind) => WorkerJobs.IsSupported(kind.ToString());
}
