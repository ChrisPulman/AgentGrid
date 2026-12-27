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

/// <summary>Acts for a user who has not signed in since Windows started. Windows allows this only to its own account and needs no password for it.</summary>
[SupportedOSPlatform("windows")]
internal sealed class UserLogon : IDisposable
{
    /// <summary>The way scheduled tasks sign in.</summary>
    private const int BatchLogon = 4;

    /// <summary>Asks what kind of administrator token a token is.</summary>
    private const int ElevationKind = 18;

    /// <summary>Asks for the other token of an administrator.</summary>
    private const int LinkedToken = 19;

    /// <summary>The token has administrator rights and there is one without.</summary>
    private const int Elevated = 2;

    /// <summary>The token has the usual rights and there is one with those of an administrator.</summary>
    private const int Limited = 3;

    /// <summary>The 64-bit fields that name who signs the user in.</summary>
    private const int SourceFields = 2;

    /// <summary>The 64-bit fields for the limits of the new session.</summary>
    private const int QuotaFields = 6;

    /// <summary>The pointer-sized fields that describe a profile.</summary>
    private const int ProfileFields = 7;

    /// <summary>The field of the profile that holds its opened settings.</summary>
    private const int SettingsField = 6;

    /// <summary>Loads a profile without messages on a screen. The number belongs in the upper half of its field.</summary>
    private const ulong Quiet = 1UL << 32;

    /// <summary>The number of a request that needs no password. Local accounts and domains use the same one.</summary>
    private const int NoPassword = 12;

    /// <summary>The pointer-sized fields of such a request.</summary>
    private const int RequestFields = 5;

    /// <summary>The field of the request with the domain. The one with the name is the second.</summary>
    private const int DomainField = 3;

    /// <summary>The name of this program.</summary>
    private const string Program = "AgentGrid";

    /// <summary>Checks the users of this computer.</summary>
    private const string LocalAccounts = "MICROSOFT_AUTHENTICATION_PACKAGE_V1_0";

    /// <summary>Checks the users of a domain.</summary>
    private const string Domains = "Kerberos";

    /// <summary>The bits of a length.</summary>
    private const int LengthBits = 16;

    /// <summary>The opened settings of the user.</summary>
    private readonly SafeRegistryHandle _settings;

    /// <summary>Initializes a new instance of the <see cref="UserLogon"/> class.</summary>
    /// <param name="token">The user's token.</param>
    /// <param name="settings">The opened settings of the user.</param>
    private UserLogon(SafeAccessTokenHandle token, SafeRegistryHandle settings)
    {
        Token = token;
        _settings = settings;
    }

    /// <summary>Gets the user's token.</summary>
    public SafeAccessTokenHandle Token { get; }

    /// <inheritdoc/>
    public void Dispose()
    {
        _ = NativeMethods.UnloadUserProfile(Token, _settings);
        _settings.Dispose();
        Token.Dispose();
    }

    /// <summary>Signs a user in and loads the user's profile.</summary>
    /// <param name="userSid">The user.</param>
    /// <param name="isAdministrator">Whether to act with all rights of the user.</param>
    /// <returns>What acts for the user.</returns>
    /// <exception cref="Win32Exception">Windows refused, for example because this kind of account needs a password.</exception>
    /// <exception cref="IdentityNotMappedException">The domain of the user cannot be asked now.</exception>
    internal static UserLogon Create(string userSid, bool isAdministrator)
    {
        var account = new SecurityIdentifier(userSid).Translate(typeof(NTAccount)).Value;
        var slash = account.IndexOf('\\', StringComparison.Ordinal);
        var name = account[(slash + 1)..];
        var token = ChooseRights(SignIn(name, account[..Math.Max(slash, 0)]), isAdministrator);
        try
        {
            return new(token, LoadProfile(token, name));
        }
        catch
        {
            token.Dispose();
            throw;
        }
    }

    /// <summary>Gives agents the rights the user normally has, or those of an administrator when the owner of this computer wants that. Windows has a token for each.</summary>
    /// <param name="token">One of the tokens.</param>
    /// <param name="isAdministrator">Whether to use all rights of the user.</param>
    /// <returns>The token to use.</returns>
    internal static SafeAccessTokenHandle ChooseRights(SafeAccessTokenHandle token, bool isAdministrator)
    {
        if (!NativeMethods.GetTokenInformation(token, ElevationKind, out var kind, sizeof(int), out _)
            || kind != (isAdministrator ? Limited : Elevated)
            || !NativeMethods.GetTokenInformation(token, LinkedToken, out var linked, nint.Size, out _))
        {
            // The token is the right one already, or the user is no administrator.
            return token;
        }

        token.Dispose();
        return new(linked);
    }

    /// <summary>Signs a user in.</summary>
    /// <param name="name">The user's name.</param>
    /// <param name="domain">The computer or domain that knows the user.</param>
    /// <returns>The token.</returns>
    private static SafeAccessTokenHandle SignIn(string name, string domain)
    {
        var isLocal = StringComparer.OrdinalIgnoreCase.Compare(domain, Environment.MachineName) == 0;
        var origin = Marshal.StringToHGlobalAnsi(Program);
        var method = Marshal.StringToHGlobalAnsi(isLocal ? LocalAccounts : Domains);
        var header = RequestFields * nint.Size;
        var length = header + ((name.Length + domain.Length) * sizeof(char));
        var request = Marshal.AllocHGlobal(length);
        try
        {
            // The names have to follow the request directly.
            Marshal.WriteIntPtr(request, NoPassword);
            WriteText(request, 1, header, name);
            WriteText(request, DomainField, header + (name.Length * sizeof(char)), domain);
            return SignIn([Describe(Program.Length), origin], [Describe(isLocal ? LocalAccounts.Length : Domains.Length), method], request, length);
        }
        finally
        {
            Marshal.FreeHGlobal(request);
            Marshal.FreeHGlobal(method);
            Marshal.FreeHGlobal(origin);
        }
    }

    /// <summary>Hands a request to Windows.</summary>
    /// <param name="origin">Describes who asks.</param>
    /// <param name="method">Describes who checks the user.</param>
    /// <param name="request">The request.</param>
    /// <param name="length">Its length in bytes.</param>
    /// <returns>The token.</returns>
    private static SafeAccessTokenHandle SignIn(Span<nint> origin, Span<nint> method, nint request, int length)
    {
        Check(NativeMethods.LsaRegisterLogonProcess(ref origin[0], out var authority, out _), "Windows does not let this service sign users in");
        Span<ulong> source = stackalloc ulong[SourceFields];
        source.Clear();
        "AgentGrd"u8.CopyTo(MemoryMarshal.AsBytes(source));
        Span<ulong> quotas = stackalloc ulong[QuotaFields];
        try
        {
            Check(NativeMethods.LsaLookupAuthenticationPackage(authority, ref method[0], out var package), "Windows does not know this kind of account");
            var status = NativeMethods.LsaLogonUser(
                authority,
                ref origin[0],
                BatchLogon,
                package,
                request,
                length,
                0,
                ref source[0],
                out var answer,
                out _,
                out _,
                out var token,
                ref quotas[0],
                out _);
            Check(status, "Windows did not sign the user in");
            _ = NativeMethods.LsaFreeReturnBuffer(answer);
            return token;
        }
        finally
        {
            _ = NativeMethods.LsaDeregisterLogonProcess(authority);
        }
    }

    /// <summary>Checks a status of the sign-in.</summary>
    /// <param name="status">The status.</param>
    /// <param name="problem">What a bad status means.</param>
    /// <exception cref="Win32Exception">The status is bad.</exception>
    private static void Check(int status, string problem)
    {
        if (status == 0)
        {
            return;
        }

        var error = NativeMethods.LsaNtStatusToWinError(status);
        throw new Win32Exception(error, $"{problem}: {Marshal.GetPInvokeErrorMessage(error)} (0x{status:X8})");
    }

    /// <summary>Describes the length of a text and of the memory it is in, which are the same.</summary>
    /// <param name="length">The length in bytes.</param>
    /// <returns>The field.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static nint Describe(int length) => length | (length << LengthBits);

    /// <summary>Writes a text behind a request and its description into the request.</summary>
    /// <param name="request">The request.</param>
    /// <param name="field">The first of the two fields that describe the text.</param>
    /// <param name="offset">Where the text goes.</param>
    /// <param name="value">The text.</param>
    private static void WriteText(nint request, int field, int offset, string value)
    {
        Marshal.WriteIntPtr(request, field * nint.Size, Describe(value.Length * sizeof(char)));
        Marshal.WriteIntPtr(request, (field + 1) * nint.Size, request + offset);
        Marshal.Copy(value.ToCharArray(), 0, request + offset, value.Length);
    }

    /// <summary>Loads the profile, which holds the user's folders and variables.</summary>
    /// <param name="token">The user's token.</param>
    /// <param name="name">The user's name.</param>
    /// <returns>The opened settings.</returns>
    /// <exception cref="Win32Exception">The profile cannot be loaded.</exception>
    private static SafeRegistryHandle LoadProfile(SafeAccessTokenHandle token, string name)
    {
        Span<nint> profile = stackalloc nint[ProfileFields];
        profile.Clear();
        profile[0] = (nint)((uint)(ProfileFields * nint.Size) | Quiet);
        profile[1] = Marshal.StringToHGlobalUni(name);
        try
        {
            return NativeMethods.LoadUserProfileW(token, ref profile[0]) ? new(profile[SettingsField], ownsHandle: false) : throw new Win32Exception();
        }
        finally
        {
            Marshal.FreeHGlobal(profile[1]);
        }
    }
}
