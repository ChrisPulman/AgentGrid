// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace AgentGrid.Node.Service;

/// <summary>Owns a process that the system service started inside a user's session. Disposing it ends the process and its children.</summary>
[SupportedOSPlatform("windows")]
internal sealed class UserProcess : IDisposable
{
    /// <summary>The value that asks for every right the source token has.</summary>
    private const uint MaximumAllowed = 0x0200_0000;

    /// <summary>Lets the new token be used as an identity.</summary>
    private const int SecurityIdentification = 1;

    /// <summary>Asks for a token that can start a process.</summary>
    private const int PrimaryToken = 1;

    /// <summary>The kind of token setting that names who owns new files.</summary>
    private const int OwnerSetting = 4;

    /// <summary>Starts suspended and with a Unicode environment.</summary>
    private const uint CreationFlags = 0x0000_0004 | 0x0000_0400;

    /// <summary>Starts with a console that has no window.</summary>
    private const uint HiddenConsole = 0x0800_0000;

    /// <summary>
    /// Starts without a console. Windows Installer ends programs through their console, and when that console is in the session of the services,
    /// it cannot start another program afterwards, such as the one that closes the firewall.
    /// </summary>
    private const uint NoConsole = 0x0000_0008;

    /// <summary>The kind of job setting that holds the limit flags.</summary>
    private const int ExtendedLimits = 9;

    /// <summary>Ends the processes of the job together with it. Only AgentGrid itself, which the node starts for a question, asks to stay out of the job.</summary>
    private const ulong JobLimits = 0x2000 | 0x0800;

    /// <summary>The 64-bit fields in the job settings on a 64-bit system.</summary>
    private const int JobFields = 18;

    /// <summary>The field of the job settings that holds the flags.</summary>
    private const int FlagsField = 2;

    /// <summary>The pointer-sized fields in the window settings on a 64-bit system.</summary>
    private const int StartupFields = 13;

    /// <summary>The field of the window settings that names the desktop.</summary>
    private const int DesktopField = 2;

    /// <summary>The pointer-sized fields that describe a new process.</summary>
    private const int InformationFields = 3;

    /// <summary>The pointer-sized fields that describe a session.</summary>
    private const int SessionFields = 3;

    /// <summary>The job that ties the process to this service.</summary>
    private readonly SafeFileHandle _job;

    /// <summary>The process.</summary>
    private readonly SafeProcessHandle _process;

    /// <summary>The user the process runs for.</summary>
    private readonly SafeAccessTokenHandle _token;

    /// <summary>What to let go at the end, when that user is not signed in.</summary>
    private readonly UserLogon? _user;

    /// <summary>Initializes a new instance of the <see cref="UserProcess"/> class.</summary>
    /// <param name="job">The job.</param>
    /// <param name="process">The process.</param>
    /// <param name="token">The user the process runs for.</param>
    /// <param name="user">The user to let go at the end, or <see langword="null"/>.</param>
    private UserProcess(SafeFileHandle job, SafeProcessHandle process, SafeAccessTokenHandle token, UserLogon? user)
    {
        _job = job;
        _process = process;
        _token = token;
        _user = user;
    }

    /// <summary>Gets a value indicating whether the process runs without its user.</summary>
    public bool IsAway => _user is not null;

    /// <summary>Gets a value indicating whether the process has ended.</summary>
    public bool HasExited => NativeMethods.WaitForSingleObject(_process, 0) == 0;

    /// <summary>Gets the exit code, which says something once the process has ended.</summary>
    public uint ExitCode => NativeMethods.GetExitCodeProcess(_process, out var code) ? code : 0;

    /// <inheritdoc/>
    public void Dispose()
    {
        _job.Dispose();
        _process.Dispose();
        _token.Dispose();
        _user?.Dispose();
    }

    /// <summary>Starts a process in a user's session.</summary>
    /// <param name="userSid">The user.</param>
    /// <param name="command">The command line.</param>
    /// <param name="isAdministrator">Whether the process gets all rights of the user.</param>
    /// <returns>The process, or <see langword="null"/> when the user is not signed in.</returns>
    internal static UserProcess? TryStart(string userSid, string command, bool isAdministrator)
    {
        using var token = FindToken(userSid) is { } found ? UserLogon.ChooseRights(found, isAdministrator) : null;
        return token is null ? null : Start(token, command, "winsta0\\default", null, isAdministrator);
    }

    /// <summary>Starts a process for a user who is not signed in.</summary>
    /// <param name="userSid">The user.</param>
    /// <param name="command">The command line.</param>
    /// <param name="isAdministrator">Whether the process gets all rights of the user.</param>
    /// <returns>The process.</returns>
    /// <exception cref="Win32Exception">Windows does not allow it for this user.</exception>
    internal static UserProcess StartAway(string userSid, string command, bool isAdministrator)
    {
        var user = UserLogon.Create(userSid, isAdministrator);
        try
        {
            // Without a name, Windows creates a desktop nobody sees.
            return Start(user.Token, command, string.Empty, user, isAdministrator);
        }
        catch
        {
            user.Dispose();
            throw;
        }
    }

    /// <summary>Lets the files that a process creates belong to its user. With the rights of an administrator, they would belong to all administrators.</summary>
    /// <param name="user">The user's token.</param>
    /// <param name="token">The token of the process.</param>
    /// <exception cref="Win32Exception">Windows refused.</exception>
    internal static void OwnFiles(SafeAccessTokenHandle user, SafeAccessTokenHandle token)
    {
        var name = new SecurityIdentifier(WindowsIdentity.RunImpersonated(user, GetCurrentSid)!);
        var bytes = new byte[name.BinaryLength];
        name.GetBinaryForm(bytes, 0);
        var owner = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            if (!NativeMethods.SetTokenInformation(token, OwnerSetting, owner.AddrOfPinnedObject(), nint.Size))
            {
                throw new Win32Exception();
            }
        }
        finally
        {
            owner.Free();
        }
    }

    /// <summary>Checks whether a user is signed in.</summary>
    /// <param name="userSid">The user.</param>
    /// <returns>Whether there is a session.</returns>
    internal static bool IsSignedIn(string userSid)
    {
        using var token = FindToken(userSid);
        return token is not null;
    }

    /// <summary>Opens a file with the rights of the user the process runs for. So the service never reads what that user may not read.</summary>
    /// <param name="path">The file.</param>
    /// <returns>The content.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal FileStream OpenFile(string path) =>
        WindowsIdentity.RunImpersonated(_token, () => new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read));

    /// <summary>Finds the token of a signed-in user.</summary>
    /// <param name="userSid">The user.</param>
    /// <returns>The token, or <see langword="null"/> when the user is not signed in.</returns>
    private static SafeAccessTokenHandle? FindToken(string userSid)
    {
        foreach (var session in GetSessions())
        {
            if (!NativeMethods.WTSQueryUserToken(session, out var token))
            {
                token.Dispose();
                continue;
            }

            if (string.Equals(WindowsIdentity.RunImpersonated(token, GetCurrentSid), userSid, StringComparison.OrdinalIgnoreCase))
            {
                return token;
            }

            token.Dispose();
        }

        return null;
    }

    /// <summary>Gets the user this thread acts for.</summary>
    /// <returns>The user's identifier.</returns>
    private static string? GetCurrentSid()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return identity.User?.Value;
    }

    /// <summary>Lists the sessions on this machine.</summary>
    /// <returns>The session numbers.</returns>
    private static int[] GetSessions()
    {
        if (!NativeMethods.WTSEnumerateSessionsW(0, 0, 1, out var list, out var count))
        {
            return [];
        }

        try
        {
            // Each entry holds the session number, a pointer to its name and its state.
            var size = nint.Size * SessionFields;
            var sessions = new int[count];
            for (var index = 0; index < count; index++)
            {
                sessions[index] = Marshal.ReadInt32(list, index * size);
            }

            return sessions;
        }
        finally
        {
            NativeMethods.WTSFreeMemory(list);
        }
    }

    /// <summary>Starts a process with a user's token.</summary>
    /// <param name="token">The token.</param>
    /// <param name="command">The command line.</param>
    /// <param name="desktop">The desktop.</param>
    /// <param name="user">The user to let go at the end, or <see langword="null"/>.</param>
    /// <param name="isAdministrator">Whether the token may have all rights of the user.</param>
    /// <returns>The process.</returns>
    /// <exception cref="Win32Exception">Windows refused.</exception>
    private static UserProcess Start(SafeAccessTokenHandle token, string command, string desktop, UserLogon? user, bool isAdministrator)
    {
        if (!NativeMethods.DuplicateTokenEx(token, MaximumAllowed, 0, SecurityIdentification, PrimaryToken, out var primary))
        {
            throw new Win32Exception();
        }

        SafeFileHandle? job = null;
        nint environment = 0;
        try
        {
            if (isAdministrator)
            {
                OwnFiles(token, primary);
            }

            if (!NativeMethods.CreateEnvironmentBlock(out environment, primary, inherit: false))
            {
                throw new Win32Exception();
            }

            job = CreateJob();
            return new(job, Start(primary, command, desktop, environment, job, CreationFlags | (user is null ? HiddenConsole : NoConsole)), primary, user);
        }
        catch
        {
            job?.Dispose();
            primary.Dispose();
            throw;
        }
        finally
        {
            if (environment != 0)
            {
                _ = NativeMethods.DestroyEnvironmentBlock(environment);
            }
        }
    }

    /// <summary>Starts a process inside a job.</summary>
    /// <param name="token">The user's token.</param>
    /// <param name="command">The command line.</param>
    /// <param name="desktop">The desktop.</param>
    /// <param name="environment">The user's environment.</param>
    /// <param name="job">The job.</param>
    /// <param name="flags">How to start it.</param>
    /// <returns>The process.</returns>
    /// <exception cref="Win32Exception">Windows refused.</exception>
    private static SafeProcessHandle Start(SafeAccessTokenHandle token, string command, string desktop, nint environment, SafeFileHandle job, uint flags)
    {
        Span<nint> startup = stackalloc nint[StartupFields];
        startup.Clear();
        startup[0] = StartupFields * nint.Size;
        startup[DesktopField] = Marshal.StringToHGlobalUni(desktop);
        Span<nint> information = stackalloc nint[InformationFields];
        information.Clear();
        var line = $"{command}\0".ToCharArray();
        var folder = Environment.GetFolderPath(Environment.SpecialFolder.System);
        var isStarted = NativeMethods.CreateProcessAsUserW(
            token,
            null,
            ref line[0],
            0,
            0,
            inherit: false,
            flags,
            environment,
            folder,
            ref startup[0],
            ref information[0]);
        var problem = Marshal.GetLastPInvokeError();
        Marshal.FreeHGlobal(startup[DesktopField]);
        if (!isStarted)
        {
            throw new Win32Exception(problem);
        }

        var process = new SafeProcessHandle(information[0], ownsHandle: true);
        using var thread = new SafeFileHandle(information[1], ownsHandle: true);

        // The process is suspended until it is in the job, so it can never outlive the service.
        if (NativeMethods.AssignProcessToJobObject(job, process) && NativeMethods.ResumeThread(thread) != uint.MaxValue)
        {
            return process;
        }

        var error = new Win32Exception();
        _ = NativeMethods.TerminateProcess(process, 1);
        process.Dispose();
        throw error;
    }

    /// <summary>Creates a job that ends its processes when it closes.</summary>
    /// <returns>The job.</returns>
    /// <exception cref="Win32Exception">Windows refused.</exception>
    private static SafeFileHandle CreateJob()
    {
        var job = NativeMethods.CreateJobObjectW(0, null);
        Span<ulong> settings = stackalloc ulong[JobFields];
        settings.Clear();
        settings[FlagsField] = JobLimits;
        if (!job.IsInvalid && NativeMethods.SetInformationJobObject(job, ExtendedLimits, ref settings[0], JobFields * sizeof(ulong)))
        {
            return job;
        }

        var error = new Win32Exception();
        job.Dispose();
        throw error;
    }
}
