using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Uicheck.Cli;

// The job object of the tests of a run on Windows: one job for the life of the process, made
// with the limit that kills every process of the job when its last handle closes. The handle
// is never closed by the program: Windows closes it when the process ends, however it ends
// (a closed console or a shutdown too, which end the process after their handler without the
// cleanup of the run), and the test host, the driver of Playwright and the browser go with
// it. A process the child started before it was put into the job is not in it: the window is
// the start of dotnet. Only Windows calls it. UNTESTED: written for Windows and only compiled
// on Linux.
internal static partial class WindowsJob
{
    // The class of the information that holds the limits of a job.
    private const int ExtendedLimitInformation = 9;

    // The limit that kills the processes of the job when its last handle closes.
    private const uint KillOnJobClose = 0x00002000;

    private static readonly Lock _gate = new();
    private static nint _job;

    // Puts the process into the job, made at the first call; false when it could not be.
    internal static bool Assign(Process process)
    {
        ArgumentNullException.ThrowIfNull(process);

        nint job = Job();
        return job != 0 && AssignProcessToJobObject(job, process.SafeHandle);
    }

    // The job of the process, made once with the limit; 0 when it could not be made.
    private static nint Job()
    {
        lock (_gate)
        {
            if (_job != 0)
            {
                return _job;
            }

            nint made = CreateJobObjectW(attributes: 0, name: null);
            if (made == 0)
            {
                return 0;
            }

            ExtendedLimits limits = new() { LimitFlags = KillOnJobClose };
            if (!SetInformationJobObject(made, ExtendedLimitInformation, ref limits, (uint)Marshal.SizeOf<ExtendedLimits>()))
            {
                // A job without the limit would kill nothing: it is never used.
                _ = CloseHandle(made);
                return 0;
            }

            _job = made;
            return _job;
        }
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateJobObjectW(nint attributes, string? name);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetInformationJobObject(nint job, int infoClass, ref ExtendedLimits info, uint length);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AssignProcessToJobObject(nint job, SafeHandle process);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint handle);

    // JOBOBJECT_EXTENDED_LIMIT_INFORMATION: the basic limits, the I/O counters and the memory
    // limits, in the natural layout of the platform.
    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimits
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public nuint MinimumWorkingSetSize;
        public nuint MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
        public nuint ProcessMemoryLimit;
        public nuint JobMemoryLimit;
        public nuint PeakProcessMemoryUsed;
        public nuint PeakJobMemoryUsed;
    }
}
