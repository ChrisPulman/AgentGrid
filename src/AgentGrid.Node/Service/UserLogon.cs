// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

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

    /// <summary>Asks for the token without administrator rights.</summary>
    private const int LinkedToken = 19;

    /// <summary>The token has administrator rights and there is one without.</summary>
    private const int Elevated = 2;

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
    /// <returns>The user, or <see langword="null"/> when Windows needs a password for this kind of account.</returns>
    internal static UserLogon? TryCreate(string userSid)
    {
        string account;
        try
        {
            account = new SecurityIdentifier(userSid).Translate(typeof(NTAccount)).Value;
        }
        catch (IdentityNotMappedException)
        {
            // The domain cannot be asked now.
            return null;
        }

        var slash = account.IndexOf('\\', StringComparison.Ordinal);
        var name = account[(slash + 1)..];
        if (SignIn(name, account[..Math.Max(slash, 0)]) is not { } full)
        {
            return null;
        }

        var token = DropAdministratorRights(full);
        if (LoadProfile(token, name) is { } settings)
        {
            return new(token, settings);
        }

        token.Dispose();
        return null;
    }

    /// <summary>Signs a user in.</summary>
    /// <param name="name">The user's name.</param>
    /// <param name="domain">The computer or domain that knows the user.</param>
    /// <returns>The token, or <see langword="null"/> when Windows refuses.</returns>
    private static SafeAccessTokenHandle? SignIn(string name, string domain)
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
    /// <returns>The token, or <see langword="null"/> when Windows refuses.</returns>
    private static SafeAccessTokenHandle? SignIn(Span<nint> origin, Span<nint> method, nint request, int length)
    {
        if (NativeMethods.LsaRegisterLogonProcess(ref origin[0], out var authority, out _) != 0)
        {
            return null;
        }

        Span<ulong> source = stackalloc ulong[SourceFields];
        source.Clear();
        "AgentGrd"u8.CopyTo(MemoryMarshal.AsBytes(source));
        Span<ulong> quotas = stackalloc ulong[QuotaFields];
        try
        {
            if (NativeMethods.LsaLookupAuthenticationPackage(authority, ref method[0], out var package) != 0)
            {
                return null;
            }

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
            if (status != 0)
            {
                token.Dispose();
                return null;
            }

            _ = NativeMethods.LsaFreeReturnBuffer(answer);
            return token;
        }
        finally
        {
            _ = NativeMethods.LsaDeregisterLogonProcess(authority);
        }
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

    /// <summary>Gives agents the rights the user normally has, not those of an administrator.</summary>
    /// <param name="token">The token.</param>
    /// <returns>The token to use.</returns>
    private static SafeAccessTokenHandle DropAdministratorRights(SafeAccessTokenHandle token)
    {
        if (!NativeMethods.GetTokenInformation(token, ElevationKind, out var kind, sizeof(int), out _)
            || kind != Elevated
            || !NativeMethods.GetTokenInformation(token, LinkedToken, out var linked, nint.Size, out _))
        {
            return token;
        }

        token.Dispose();
        return new(linked);
    }

    /// <summary>Loads the profile, which holds the user's folders and variables.</summary>
    /// <param name="token">The user's token.</param>
    /// <param name="name">The user's name.</param>
    /// <returns>The opened settings, or <see langword="null"/> when the profile cannot be loaded.</returns>
    private static SafeRegistryHandle? LoadProfile(SafeAccessTokenHandle token, string name)
    {
        Span<nint> profile = stackalloc nint[ProfileFields];
        profile.Clear();
        profile[0] = (nint)((uint)(ProfileFields * nint.Size) | Quiet);
        profile[1] = Marshal.StringToHGlobalUni(name);
        try
        {
            return NativeMethods.LoadUserProfileW(token, ref profile[0]) ? new(profile[SettingsField], ownsHandle: false) : null;
        }
        finally
        {
            Marshal.FreeHGlobal(profile[1]);
        }
    }
}
