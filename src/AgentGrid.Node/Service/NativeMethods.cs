// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace AgentGrid.Node.Service;

/// <summary>Declares the Windows calls that start a process in another session.</summary>
[SupportedOSPlatform("windows")]
internal static partial class NativeMethods
{
    /// <summary>The library with process and job calls.</summary>
    private const string Kernel = "kernel32.dll";

    /// <summary>The library with token calls.</summary>
    private const string Security = "advapi32.dll";

    /// <summary>The library with session calls.</summary>
    private const string Sessions = "wtsapi32.dll";

    /// <summary>The library with profile calls.</summary>
    private const string Profiles = "userenv.dll";

    /// <summary>The library that starts programs with other rights.</summary>
    private const string Shell = "shell32.dll";

    /// <summary>The library with window calls.</summary>
    private const string Windows = "user32.dll";

    /// <summary>The library that signs users in.</summary>
    private const string Authority = "secur32.dll";

    /// <summary>Gets the token of the user signed in to a session.</summary>
    /// <param name="session">The session.</param>
    /// <param name="token">The token.</param>
    /// <returns>Whether the call succeeded.</returns>
    [LibraryImport(Sessions, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool WTSQueryUserToken(int session, out SafeAccessTokenHandle token);

    /// <summary>Lists sessions.</summary>
    /// <param name="server">Zero for this machine.</param>
    /// <param name="reserved">Always zero.</param>
    /// <param name="version">Always one.</param>
    /// <param name="list">The entries.</param>
    /// <param name="count">The number of entries.</param>
    /// <returns>Whether the call succeeded.</returns>
    [LibraryImport(Sessions, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool WTSEnumerateSessionsW(nint server, int reserved, int version, out nint list, out int count);

    /// <summary>Frees memory from a session call.</summary>
    /// <param name="memory">The memory.</param>
    [LibraryImport(Sessions)]
    internal static partial void WTSFreeMemory(nint memory);

    /// <summary>Copies a token.</summary>
    /// <param name="token">The token.</param>
    /// <param name="access">The rights to ask for.</param>
    /// <param name="attributes">Zero for the default security.</param>
    /// <param name="level">The impersonation level.</param>
    /// <param name="kind">The kind of token.</param>
    /// <param name="copy">The copy.</param>
    /// <returns>Whether the call succeeded.</returns>
    [LibraryImport(Security, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool DuplicateTokenEx(SafeAccessTokenHandle token, uint access, nint attributes, int level, int kind, out SafeAccessTokenHandle copy);

    /// <summary>Creates a user's environment variables.</summary>
    /// <param name="environment">The variables.</param>
    /// <param name="token">The user's token.</param>
    /// <param name="inherit">Whether to add this process's variables.</param>
    /// <returns>Whether the call succeeded.</returns>
    [LibraryImport(Profiles, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool CreateEnvironmentBlock(out nint environment, SafeAccessTokenHandle token, [MarshalAs(UnmanagedType.Bool)] bool inherit);

    /// <summary>Loads a user's profile.</summary>
    /// <param name="token">The user's token.</param>
    /// <param name="profile">The first field of the description of the profile.</param>
    /// <returns>Whether the call succeeded.</returns>
    [LibraryImport(Profiles, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool LoadUserProfileW(SafeAccessTokenHandle token, ref nint profile);

    /// <summary>Lets go of a user's profile.</summary>
    /// <param name="token">The user's token.</param>
    /// <param name="settings">The opened settings from the description of the profile.</param>
    /// <returns>Whether the call succeeded.</returns>
    [LibraryImport(Profiles, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool UnloadUserProfile(SafeAccessTokenHandle token, SafeRegistryHandle settings);

    /// <summary>Reads something about a token.</summary>
    /// <param name="token">The token.</param>
    /// <param name="kind">What to read.</param>
    /// <param name="value">The answer.</param>
    /// <param name="size">The size of the answer.</param>
    /// <param name="needed">The size that is needed.</param>
    /// <returns>Whether the call succeeded.</returns>
    [LibraryImport(Security, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetTokenInformation(SafeAccessTokenHandle token, int kind, out nint value, int size, out int needed);

    /// <summary>Changes something about a token.</summary>
    /// <param name="token">The token.</param>
    /// <param name="kind">What to change.</param>
    /// <param name="value">The value.</param>
    /// <param name="size">The size of the value.</param>
    /// <returns>Whether the call succeeded.</returns>
    [LibraryImport(Security, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetTokenInformation(SafeAccessTokenHandle token, int kind, in nint value, int size);

    /// <summary>Finds the desktop of the user.</summary>
    /// <returns>Its window, or zero.</returns>
    [LibraryImport(Windows)]
    internal static partial nint GetShellWindow();

    /// <summary>Finds the process of a window.</summary>
    /// <param name="window">The window.</param>
    /// <param name="process">The number of the process.</param>
    /// <returns>The number of the thread.</returns>
    [LibraryImport(Windows)]
    internal static partial int GetWindowThreadProcessId(nint window, out int process);

    /// <summary>Opens a process.</summary>
    /// <param name="access">The rights to ask for.</param>
    /// <param name="inherit">Whether new processes get the handle.</param>
    /// <param name="process">The number of the process.</param>
    /// <returns>The process, or zero.</returns>
    [LibraryImport(Kernel, SetLastError = true)]
    internal static partial nint OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int process);

    /// <summary>Lets go of something that was opened.</summary>
    /// <param name="handle">The thing.</param>
    /// <returns>Whether the call succeeded.</returns>
    [LibraryImport(Kernel, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool CloseHandle(nint handle);

    /// <summary>Prepares a list of settings for a new process.</summary>
    /// <param name="list">The memory for the list, or zero to ask for its size.</param>
    /// <param name="count">The number of settings.</param>
    /// <param name="flags">Always zero.</param>
    /// <param name="size">The size of the memory.</param>
    /// <returns>Whether the call succeeded.</returns>
    [LibraryImport(Kernel, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool InitializeProcThreadAttributeList(nint list, int count, int flags, ref nint size);

    /// <summary>Adds a setting for a new process.</summary>
    /// <param name="list">The list.</param>
    /// <param name="flags">Always zero.</param>
    /// <param name="kind">The kind of setting.</param>
    /// <param name="value">The value, which has to stay where it is.</param>
    /// <param name="size">The size of the value.</param>
    /// <param name="previous">Always zero.</param>
    /// <param name="needed">Not used, always zero.</param>
    /// <returns>Whether the call succeeded.</returns>
    [LibraryImport(Kernel, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool UpdateProcThreadAttribute(nint list, int flags, nint kind, nint value, nint size, nint previous, nint needed);

    /// <summary>Lets go of a list of settings.</summary>
    /// <param name="list">The list.</param>
    [LibraryImport(Kernel)]
    internal static partial void DeleteProcThreadAttributeList(nint list);

    /// <summary>Connects to the part of Windows that signs users in.</summary>
    /// <param name="name">The first field of the name of this program.</param>
    /// <param name="authority">The connection.</param>
    /// <param name="mode">Not used.</param>
    /// <returns>Zero on success.</returns>
    [LibraryImport(Authority)]
    internal static partial int LsaRegisterLogonProcess(ref nint name, out nint authority, out uint mode);

    /// <summary>Closes the connection.</summary>
    /// <param name="authority">The connection.</param>
    /// <returns>Zero on success.</returns>
    [LibraryImport(Authority)]
    internal static partial int LsaDeregisterLogonProcess(nint authority);

    /// <summary>Finds the number of a way to check users.</summary>
    /// <param name="authority">The connection.</param>
    /// <param name="name">The first field of its name.</param>
    /// <param name="package">Its number.</param>
    /// <returns>Zero on success.</returns>
    [LibraryImport(Authority)]
    internal static partial int LsaLookupAuthenticationPackage(nint authority, ref nint name, out uint package);

    /// <summary>Signs a user in.</summary>
    /// <param name="authority">The connection.</param>
    /// <param name="origin">The first field of the name of who asks.</param>
    /// <param name="logonType">The kind of session.</param>
    /// <param name="package">The number of the way to check the user.</param>
    /// <param name="request">Names the user.</param>
    /// <param name="length">The length of the request in bytes.</param>
    /// <param name="groups">Zero for the user's own groups.</param>
    /// <param name="source">The first field of the name of this program.</param>
    /// <param name="answer">What the package says about the user.</param>
    /// <param name="answerLength">The length of the answer.</param>
    /// <param name="logonId">The number of the session.</param>
    /// <param name="token">The user's token.</param>
    /// <param name="quotas">The first field of the limits of the session.</param>
    /// <param name="reason">Why the user is refused.</param>
    /// <returns>Zero on success.</returns>
    [LibraryImport(Authority)]
    internal static partial int LsaLogonUser(
        nint authority,
        ref nint origin,
        int logonType,
        uint package,
        nint request,
        int length,
        nint groups,
        ref ulong source,
        out nint answer,
        out uint answerLength,
        out long logonId,
        out SafeAccessTokenHandle token,
        ref ulong quotas,
        out int reason);

    /// <summary>Frees what a package says about a user.</summary>
    /// <param name="answer">The answer.</param>
    /// <returns>Zero on success.</returns>
    [LibraryImport(Authority)]
    internal static partial int LsaFreeReturnBuffer(nint answer);

    /// <summary>Translates a status of the sign-in into an error of Windows.</summary>
    /// <param name="status">The status.</param>
    /// <returns>The error.</returns>
    [LibraryImport(Security)]
    internal static partial int LsaNtStatusToWinError(int status);

    /// <summary>Frees environment variables.</summary>
    /// <param name="environment">The variables.</param>
    /// <returns>Whether the call succeeded.</returns>
    [LibraryImport(Profiles, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool DestroyEnvironmentBlock(nint environment);

    /// <summary>Starts a process.</summary>
    /// <param name="application">Not used.</param>
    /// <param name="command">The first character of the command line, which Windows may change.</param>
    /// <param name="processAttributes">Zero for the default security.</param>
    /// <param name="threadAttributes">Zero for the default security of the thread.</param>
    /// <param name="inherit">Whether the process gets this process's handles.</param>
    /// <param name="flags">How to start.</param>
    /// <param name="environment">Zero for the variables of this process.</param>
    /// <param name="folder">The folder to start in.</param>
    /// <param name="startup">The first field of the window settings.</param>
    /// <param name="information">The first field of the new process's handles and numbers.</param>
    /// <returns>Whether the call succeeded.</returns>
    [LibraryImport(Kernel, SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool CreateProcessW(
        string? application,
        ref char command,
        nint processAttributes,
        nint threadAttributes,
        [MarshalAs(UnmanagedType.Bool)] bool inherit,
        uint flags,
        nint environment,
        string folder,
        ref nint startup,
        ref nint information);

    /// <summary>Starts a process as a user.</summary>
    /// <param name="token">The user's token.</param>
    /// <param name="application">Not used.</param>
    /// <param name="command">The first character of the command line, which Windows may change.</param>
    /// <param name="processAttributes">Zero for the default security.</param>
    /// <param name="threadAttributes">Zero for the default security of the thread.</param>
    /// <param name="inherit">Whether the process gets this process's handles.</param>
    /// <param name="flags">How to start.</param>
    /// <param name="environment">The environment variables.</param>
    /// <param name="folder">The folder to start in.</param>
    /// <param name="startup">The first field of the window settings.</param>
    /// <param name="information">The first field of the new process's handles and numbers.</param>
    /// <returns>Whether the call succeeded.</returns>
    [LibraryImport(Security, SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool CreateProcessAsUserW(
        SafeAccessTokenHandle token,
        string? application,
        ref char command,
        nint processAttributes,
        nint threadAttributes,
        [MarshalAs(UnmanagedType.Bool)] bool inherit,
        uint flags,
        nint environment,
        string folder,
        ref nint startup,
        ref nint information);

    /// <summary>Creates a job.</summary>
    /// <param name="attributes">Zero for the default security.</param>
    /// <param name="name">Not used.</param>
    /// <returns>The job.</returns>
    [LibraryImport(Kernel, SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial SafeFileHandle CreateJobObjectW(nint attributes, string? name);

    /// <summary>Changes a job.</summary>
    /// <param name="job">The job.</param>
    /// <param name="kind">The kind of setting.</param>
    /// <param name="settings">The first field of the settings.</param>
    /// <param name="size">The size of the settings.</param>
    /// <returns>Whether the call succeeded.</returns>
    [LibraryImport(Kernel, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetInformationJobObject(SafeFileHandle job, int kind, ref ulong settings, int size);

    /// <summary>Adds a process to a job.</summary>
    /// <param name="job">The job.</param>
    /// <param name="process">The process.</param>
    /// <returns>Whether the call succeeded.</returns>
    [LibraryImport(Kernel, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool AssignProcessToJobObject(SafeFileHandle job, SafeProcessHandle process);

    /// <summary>Lets a suspended thread run.</summary>
    /// <param name="thread">The thread.</param>
    /// <returns>The highest number on failure.</returns>
    [LibraryImport(Kernel, SetLastError = true)]
    internal static partial uint ResumeThread(SafeFileHandle thread);

    /// <summary>Waits for a process.</summary>
    /// <param name="process">The process.</param>
    /// <param name="milliseconds">How long to wait.</param>
    /// <returns>Zero when the process has ended.</returns>
    [LibraryImport(Kernel)]
    internal static partial uint WaitForSingleObject(SafeProcessHandle process, uint milliseconds);

    /// <summary>Ends a process.</summary>
    /// <param name="process">The process.</param>
    /// <param name="exitCode">Its exit code.</param>
    /// <returns>Whether the call succeeded.</returns>
    [LibraryImport(Kernel, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool TerminateProcess(SafeProcessHandle process, uint exitCode);

    /// <summary>Gets how a process ended.</summary>
    /// <param name="process">The process.</param>
    /// <param name="exitCode">Its exit code.</param>
    /// <returns>Whether the call succeeded.</returns>
    [LibraryImport(Kernel, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetExitCodeProcess(SafeProcessHandle process, out uint exitCode);

    /// <summary>Opens the event log.</summary>
    /// <param name="server">Nothing for this machine.</param>
    /// <param name="source">The name for the entries.</param>
    /// <returns>The log, or zero.</returns>
    [LibraryImport(Security, SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial nint RegisterEventSourceW(string? server, string source);

    /// <summary>Closes the event log.</summary>
    /// <param name="log">The log.</param>
    /// <returns>Whether the call succeeded.</returns>
    [LibraryImport(Security, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool DeregisterEventSource(nint log);

    /// <summary>Adds an entry to the event log.</summary>
    /// <param name="log">The log.</param>
    /// <param name="kind">The kind of entry.</param>
    /// <param name="category">Zero for none.</param>
    /// <param name="number">The number of the event.</param>
    /// <param name="user">Zero for none.</param>
    /// <param name="textCount">The number of texts.</param>
    /// <param name="dataSize">The size of the data.</param>
    /// <param name="texts">The first pointer to a text.</param>
    /// <param name="data">Zero for no data.</param>
    /// <returns>Whether the call succeeded.</returns>
    [LibraryImport(Security, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool ReportEventW(
        nint log,
        ushort kind,
        ushort category,
        uint number,
        nint user,
        ushort textCount,
        uint dataSize,
        in nint texts,
        nint data);

    /// <summary>Starts a program with a verb, such as the one for more rights.</summary>
    /// <param name="request">The first of fourteen fields that describe the program. The last one receives the process.</param>
    /// <returns>Whether the call succeeded.</returns>
    [LibraryImport(Shell, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool ShellExecuteExW(ref nint request);
}
