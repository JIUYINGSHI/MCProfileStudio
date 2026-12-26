using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace McProfileStudio;

internal sealed class PrivateDesktopClient : IDisposable
{
    private const uint DesktopAccess = 0x0001 | 0x0002 | 0x0040 | 0x0080;
    private const uint StartUseStandardHandles = 0x00000100;
    private const uint CreateUnicodeEnvironment = 0x00000400;
    private const uint ExtendedStartupInfo = 0x00080000;
    private const uint CreateNoWindow = 0x08000000;
    private readonly DesktopHandle desktop;
    public Process Process { get; }
    public StreamReader Output { get; }
    public StreamReader Error { get; }

    private PrivateDesktopClient(DesktopHandle desktop, Process process, AnonymousPipeServerStream output, AnonymousPipeServerStream error)
    {
        this.desktop = desktop;
        Process = process;
        Output = new StreamReader(output, Encoding.UTF8);
        Error = new StreamReader(error, Encoding.UTF8);
    }

    public static PrivateDesktopClient Start(ProcessStartInfo startInfo)
    {
        var name = "Fangxu-KeyScan-" + Guid.NewGuid().ToString("N");
        var desktop = CreateDesktop(name, IntPtr.Zero, IntPtr.Zero, 0, DesktopAccess, IntPtr.Zero);
        if (desktop.IsInvalid)
        {
            var failure = Marshal.GetLastWin32Error();
            desktop.Dispose();
            throw new Win32Exception(failure, "无法创建静默启动桌面。");
        }

        AnonymousPipeServerStream? output = null;
        AnonymousPipeServerStream? error = null;
        try
        {
            output = new(PipeDirection.In, HandleInheritability.Inheritable);
            error = new(PipeDirection.In, HandleInheritability.Inheritable);
            using var input = new AnonymousPipeServerStream(PipeDirection.Out, HandleInheritability.Inheritable);
            var process = StartProcess(startInfo, name, input.ClientSafePipeHandle, output.ClientSafePipeHandle, error.ClientSafePipeHandle);
            output.DisposeLocalCopyOfClientHandle();
            error.DisposeLocalCopyOfClientHandle();
            return new(desktop, process, output, error);
        }
        catch
        {
            output?.Dispose();
            error?.Dispose();
            desktop.Dispose();
            throw;
        }
    }

    private static Process StartProcess(ProcessStartInfo info, string desktop, SafePipeHandle input, SafePipeHandle output, SafePipeHandle error)
    {
        nuint size = 0;
        InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref size);
        if (size == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
        var attributes = Marshal.AllocHGlobal(checked((nint)size));
        var handles = Marshal.AllocHGlobal(3 * IntPtr.Size);
        var environment = Marshal.StringToHGlobalUni(string.Join('\0', info.Environment
            .OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .Select(pair => $"{pair.Key}={pair.Value}")) + '\0');
        var initialized = false;
        try
        {
            if (!InitializeProcThreadAttributeList(attributes, 1, 0, ref size))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            initialized = true;
            Marshal.WriteIntPtr(handles, 0, input.DangerousGetHandle());
            Marshal.WriteIntPtr(handles, IntPtr.Size, output.DangerousGetHandle());
            Marshal.WriteIntPtr(handles, 2 * IntPtr.Size, error.DangerousGetHandle());
            // Pass only the three standard pipe handles to the JVM.
            if (!UpdateProcThreadAttribute(attributes, 0, 0x00020002, handles, (nuint)(3 * IntPtr.Size), IntPtr.Zero, IntPtr.Zero))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            var startup = new StartupInfoEx
            {
                Info = new StartupInfo
                {
                    Size = Marshal.SizeOf<StartupInfoEx>(), Desktop = desktop, Flags = StartUseStandardHandles,
                    Input = input.DangerousGetHandle(), Output = output.DangerousGetHandle(), Error = error.DangerousGetHandle()
                },
                Attributes = attributes
            };
            var command = new StringBuilder(string.Join(' ', info.ArgumentList.Prepend(info.FileName).Select(Quote)));
            if (!CreateProcess(info.FileName, command, IntPtr.Zero, IntPtr.Zero, true,
                CreateUnicodeEnvironment | ExtendedStartupInfo | CreateNoWindow, environment, info.WorkingDirectory, ref startup, out var native))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "无法在独立桌面启动客户端。");
            try { return Process.GetProcessById(native.ProcessId); }
            finally
            {
                CloseHandle(native.Thread);
                CloseHandle(native.Process);
            }
        }
        finally
        {
            if (initialized) DeleteProcThreadAttributeList(attributes);
            Marshal.FreeHGlobal(environment);
            Marshal.FreeHGlobal(handles);
            Marshal.FreeHGlobal(attributes);
        }
    }

    private static string Quote(string argument)
    {
        var result = new StringBuilder("\"");
        var backslashes = 0;
        foreach (var character in argument)
        {
            if (character == '\\') { backslashes++; continue; }
            result.Append('\\', character == '"' ? backslashes * 2 + 1 : backslashes);
            result.Append(character);
            backslashes = 0;
        }
        return result.Append('\\', backslashes * 2).Append('"').ToString();
    }

    public void Dispose()
    {
        Output.Dispose();
        Error.Dispose();
        Process.Dispose();
        desktop.Dispose();
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public int Size;
        public string? Reserved, Desktop, Title;
        public uint X, Y, XSize, YSize, XChars, YChars, Fill, Flags;
        public ushort ShowWindow, ReservedSize;
        public IntPtr ReservedData, Input, Output, Error;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfoEx
    {
        public StartupInfo Info;
        public IntPtr Attributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInfo
    {
        public IntPtr Process, Thread;
        public int ProcessId, ThreadId;
    }

    private sealed class DesktopHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        public DesktopHandle() : base(true) { }
        protected override bool ReleaseHandle() => CloseDesktop(handle);
    }

    [DllImport("user32.dll", EntryPoint = "CreateDesktopW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern DesktopHandle CreateDesktop(string name, IntPtr device, IntPtr mode, uint flags, uint access, IntPtr security);

    [DllImport("user32.dll")]
    private static extern bool CloseDesktop(IntPtr desktop);

    [DllImport("kernel32.dll", EntryPoint = "CreateProcessW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcess(string executable, StringBuilder command, IntPtr processSecurity, IntPtr threadSecurity,
        bool inheritHandles, uint flags, IntPtr environment, string directory, ref StartupInfoEx startup, out ProcessInfo process);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool InitializeProcThreadAttributeList(IntPtr attributes, int count, uint flags, ref nuint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool UpdateProcThreadAttribute(IntPtr attributes, uint flags, nuint attribute, IntPtr value, nuint size,
        IntPtr previous, IntPtr returnedSize);

    [DllImport("kernel32.dll")]
    private static extern void DeleteProcThreadAttributeList(IntPtr attributes);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);
}
