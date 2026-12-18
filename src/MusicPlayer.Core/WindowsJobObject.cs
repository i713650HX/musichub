using System.Runtime.InteropServices;

namespace MusicPlayer.Core;

/// <summary>
/// Windows Job Object used to cap one plugin host at 128 MB, one process and a low
/// scheduling class. Failures degrade to no sandbox only on non-Windows platforms.
/// </summary>
internal static class WindowsJobObject
{
    private const uint JobObjectExtendedLimitInformationClass = 9;
    private const uint JobObjectLimitActiveProcess = 0x00000008;
    private const uint JobObjectLimitPriorityClass = 0x00000004;
    private const uint JobObjectLimitProcessMemory = 0x00000100;
    private const uint JobObjectLimitJobMemory = 0x00000200;
    private const uint BelowNormalPriorityClass = 0x00004000;
    private const ulong MemoryLimitBytes = 128UL * 1024UL * 1024UL;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateJobObject(IntPtr securityAttributes, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(
        IntPtr job,
        uint infoClass,
        ref JobObjectExtendedLimitInformation info,
        uint infoLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    internal static IntPtr Create()
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            return IntPtr.Zero;
        }

        try
        {
            IntPtr job = CreateJobObject(IntPtr.Zero, null);
            if (job == IntPtr.Zero)
            {
                return IntPtr.Zero;
            }

            var info = new JobObjectExtendedLimitInformation
            {
                Basic = new JobObjectBasicLimitInformation
                {
                    LimitFlags = JobObjectLimitActiveProcess
                        | JobObjectLimitPriorityClass
                        | JobObjectLimitProcessMemory
                        | JobObjectLimitJobMemory,
                    ActiveProcessLimit = 1,
                    PriorityClass = BelowNormalPriorityClass
                },
                ProcessMemoryLimit = new UIntPtr(MemoryLimitBytes),
                JobMemoryLimit = new UIntPtr(MemoryLimitBytes)
            };

            if (!SetInformationJobObject(
                    job,
                    JobObjectExtendedLimitInformationClass,
                    ref info,
                    (uint)Marshal.SizeOf<JobObjectExtendedLimitInformation>()))
            {
                CloseHandle(job);
                return IntPtr.Zero;
            }

            return job;
        }
        catch (Exception)
        {
            return IntPtr.Zero;
        }
    }

    internal static bool Assign(IntPtr job, IntPtr processHandle)
    {
        if (job == IntPtr.Zero || processHandle == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            return AssignProcessToJobObject(job, processHandle);
        }
        catch (Exception)
        {
            return false;
        }
    }

    internal static void Close(IntPtr job)
    {
        if (job == IntPtr.Zero)
        {
            return;
        }

        try
        {
            CloseHandle(job);
        }
        catch (Exception)
        {
            // Best effort.
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JobObjectBasicLimitInformation
    {
        public uint LimitFlags;
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public UIntPtr MinimumWorkingSetSize;
        public UIntPtr MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JobObjectExtendedLimitInformation
    {
        public JobObjectBasicLimitInformation Basic;
        public IoCounters Io;
        public UIntPtr ProcessMemoryLimit;
        public UIntPtr JobMemoryLimit;
        public UIntPtr PeakProcessMemoryUsed;
        public UIntPtr PeakJobMemoryUsed;
    }
}
