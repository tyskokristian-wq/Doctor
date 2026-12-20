using PCDoctorPro.Core.Enums;

namespace PCDoctorPro.Core.Exceptions;

public sealed class HardwareNotAvailableException : Exception
{
    public HardwareNotAvailableException(string message) : base(message) { }
    public HardwareNotAvailableException(string message, Exception inner) : base(message, inner) { }
}

public sealed class SafetyStopException : Exception
{
    public SafetyStopReason Reason { get; }
    public SafetyStopException(SafetyStopReason reason, string message) : base(message) => Reason = reason;
}

public sealed class TestCancelledException : Exception
{
    public TestCancelledException() : base("Test was cancelled.") { }
}

public sealed class WorkerException : Exception
{
    public WorkerException(string message) : base(message) { }
    public WorkerException(string message, Exception inner) : base(message, inner) { }
}
