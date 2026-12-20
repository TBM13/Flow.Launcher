using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Security;
using Windows.Win32.System.Threading;

namespace Flow.Launcher.Interop.Programs;

/// <summary>
/// Result of running an elevated process via <see cref="ProcessHelper.TryRunElevatedAsync"/>.
/// </summary>
public readonly record struct ElevatedProcessResult(bool CancelledByUser, int ExitCode)
{
    public bool Succeeded => !CancelledByUser && ExitCode == 0;
}

/// <summary>
/// Helper class for interacting with processes.
/// </summary>
public static class ProcessHelper
{
    private const int ErrorCancelled = 1223;

    /// <summary>
    /// Starts a process.
    /// </summary>
    /// <param name="fileName">The name of the application to start, or the name of a document that has an associated application.</param>
    /// <param name="workingDirectory">The working directory. If not specified, the current directory will be used.</param>
    /// <param name="arguments">Optional arguments to pass to the process.</param>
    /// <param name="useShellExecute">Whether to use the shell to start the process.</param>
    /// <param name="verb">Verb to use when starting the process, e.g. "runas" for elevated permissions. If not specified, no verb will be used.</param>
    /// <param name="createNoWindow">If true the process will be started without creating a new window to contain it.</param>
    /// <exception cref="InvalidOperationException"></exception>
    /// <exception cref="Win32Exception"></exception>
    public static void StartProcess(
        string fileName,
        string workingDirectory = "",
        IEnumerable<string>? arguments = null,
        bool useShellExecute = false,
        string verb = "",
        bool createNoWindow = false)
    {
        workingDirectory = string.IsNullOrEmpty(workingDirectory) ? Environment.CurrentDirectory : workingDirectory;

        if (Environment.IsPrivilegedProcess)
            throw new InvalidOperationException("Cannot start a process from a privileged context");

        ProcessStartInfo info = new()
        {
            FileName = fileName,
            WorkingDirectory = workingDirectory,
            UseShellExecute = useShellExecute,
            Verb = verb,
            CreateNoWindow = createNoWindow
        };

        if (arguments is not null)
        {
            foreach (string arg in arguments)
                info.ArgumentList.Add(arg);
        }

        Process.Start(info)?.Dispose();
    }

    /// <summary>
    /// Starts an elevated process (hidden window, <c>runas</c> verb) and asynchronously waits for it to exit.
    /// </summary>
    /// <returns>The exit code of the process.</returns>
    public static async Task<int> RunElevatedAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken = default)
    {
        ProcessStartInfo startInfo = new()
        {
            FileName = fileName,
            Verb = "runas",
            UseShellExecute = true,
            WindowStyle = ProcessWindowStyle.Hidden
        };

        foreach (string arg in arguments)
            startInfo.ArgumentList.Add(arg);

        using Process process = Process.Start(startInfo)
            ?? throw new InvalidOperationException($"Failed to start '{Path.GetFileName(fileName)}'.");

        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        return process.ExitCode;
    }

    /// <summary>
    /// Starts an elevated process and catches UAC cancellation (<c>ERROR_CANCELLED = 1223</c>).
    /// </summary>
    public static async Task<ElevatedProcessResult> TryRunElevatedAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken = default)
    {
        try
        {
            int exitCode = await RunElevatedAsync(fileName, arguments, cancellationToken).ConfigureAwait(false);
            return new ElevatedProcessResult(CancelledByUser: false, ExitCode: exitCode);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            return new ElevatedProcessResult(CancelledByUser: true, ExitCode: ErrorCancelled);
        }
    }

    /// <summary>
    /// Gets the file name of the specified process.
    /// </summary>
    /// <exception cref="PathTooLongException"></exception>
    /// <exception cref="Win32Exception"></exception>
    public static unsafe string GetProcessFileName(uint processId)
    {
        HANDLE hProcess = PInvoke.OpenProcess(
            PROCESS_ACCESS_RIGHTS.PROCESS_QUERY_LIMITED_INFORMATION,
            false,
            processId
        );

        if (hProcess.IsNull)
            throw new Win32Exception(Marshal.GetLastPInvokeError());

        try
        {
            uint capacity = PInvoke.MAX_PATH;
            char* buffer = stackalloc char[(int)capacity];

            if (!PInvoke.QueryFullProcessImageName(hProcess, PROCESS_NAME_FORMAT.PROCESS_NAME_WIN32, buffer, &capacity))
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            if (capacity >= PInvoke.MAX_PATH - 1)
                throw new PathTooLongException("Process file name is too long");

            return new string(buffer, 0, (int)capacity);
        }
        finally
        {
            PInvoke.CloseHandle(hProcess);
        }
    }

    /// <summary>
    /// Tries to get the process ID of the client connected to the specified named pipe.
    /// </summary>
    public static bool GetProcessIdFromPipeClient(NamedPipeServerStream pipe, out uint processId)
    {
        return PInvoke.GetNamedPipeClientProcessId(pipe.SafePipeHandle, out processId)
            && processId != 0;
    }

    /// <summary>
    /// Enables or disables the specified security privilege for the specified process.
    /// </summary>
    /// <exception cref="Win32Exception"></exception>
    private static unsafe void SetSecurityPrivilege(
        IntPtr processHandle, string privilegeName, TOKEN_PRIVILEGES_ATTRIBUTES attributes)
    {
        HANDLE tokenHandle = default;
        try
        {
            // Get the process token
            if (!PInvoke.OpenProcessToken(
                new HANDLE(processHandle),
                TOKEN_ACCESS_MASK.TOKEN_ADJUST_PRIVILEGES | TOKEN_ACCESS_MASK.TOKEN_QUERY,
                &tokenHandle))
                throw new Win32Exception(Marshal.GetLastPInvokeError());

            // Get the privilege LUID
            if (!PInvoke.LookupPrivilegeValue(null, privilegeName, out LUID luid))
                throw new Win32Exception(Marshal.GetLastPInvokeError());

            TOKEN_PRIVILEGES privileges = new()
            {
                PrivilegeCount = 1,
                Privileges = new()
                {
                    e0 = new LUID_AND_ATTRIBUTES
                    {
                        Luid = luid,
                        Attributes = attributes
                    }
                }
            };

            Marshal.SetLastPInvokeError(0);
            if (!PInvoke.AdjustTokenPrivileges(tokenHandle, false, &privileges, 0))
                throw new Win32Exception(Marshal.GetLastPInvokeError());

            // AdjustTokenPrivileges might return true even if the privilege was not assigned
            int error = Marshal.GetLastPInvokeError();
            if (error == (int)WIN32_ERROR.ERROR_NOT_ALL_ASSIGNED)
                throw new Win32Exception(error, $"Privilege '{privilegeName}' is not present in the token");
            if (error != 0)
                throw new Win32Exception(error);
        }
        finally
        {
            if (!tokenHandle.IsNull)
                PInvoke.CloseHandle(tokenHandle);
        }
    }

    /// <summary>
    /// Enables the specified security privilege for the specified process.
    /// </summary>
    /// <inheritdoc cref="SetSecurityPrivilege(nint, string, TOKEN_PRIVILEGES_ATTRIBUTES)" path="/exception"/>
    public static void EnableSecurityPrivilege(IntPtr processHandle, string privilegeName) =>
        SetSecurityPrivilege(processHandle, privilegeName, TOKEN_PRIVILEGES_ATTRIBUTES.SE_PRIVILEGE_ENABLED);

    /// <summary>
    /// Disables the specified security privilege for the specified process.
    /// </summary>
    /// <remarks>Only disables it. It can still be re-enabled later.</remarks>
    /// <inheritdoc cref="SetSecurityPrivilege(nint, string, TOKEN_PRIVILEGES_ATTRIBUTES)" path="/exception"/>
    public static void DisableSecurityPrivilege(IntPtr processHandle, string privilegeName) =>
        SetSecurityPrivilege(processHandle, privilegeName, 0);

    /// <summary>
    /// Permanently removes the specified security privilege from the specified process.
    /// </summary>
    /// <inheritdoc cref="SetSecurityPrivilege(nint, string, TOKEN_PRIVILEGES_ATTRIBUTES)" path="/exception"/>
    public static void RemoveSecurityPrivilege(IntPtr processHandle, string privilegeName) =>
        SetSecurityPrivilege(processHandle, privilegeName, TOKEN_PRIVILEGES_ATTRIBUTES.SE_PRIVILEGE_REMOVED);

    /// <summary>
    /// Enables the specified process to set the foreground window.
    /// </summary>
    /// <remarks>The calling process must already be able to set the foreground window.</remarks>
    /// <returns>True if successful.</returns>
    public static bool AllowSetForegroundWindow(uint processId)
        => PInvoke.AllowSetForegroundWindow(processId);
}
