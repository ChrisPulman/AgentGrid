// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.InteropServices;
using System.Text;

namespace AgentGrid.Engine.Credentials;

/// <summary>Contains the native Windows generic credential reader.</summary>
internal static partial class SecretResolver
{
    /// <summary>The generic credential type.</summary>
    private const uint GenericCredentialType = 1;

    /// <summary>The native credential library.</summary>
    private const string CredentialLibrary = "advapi32.dll";

    /// <summary>Reads a generic credential as a UTF-16 password and releases native storage.</summary>
    /// <param name="target">The exact generic credential target.</param>
    /// <returns>The stored password.</returns>
    /// <exception cref="InvalidOperationException">Windows did not return a text credential.</exception>
    private static string ReadWindowsCredential(string target)
    {
        if (!NativeMethods.CredRead(target, GenericCredentialType, 0, out var pointer))
        {
            throw new InvalidOperationException(FailureMessage);
        }

        try
        {
            var credential = Marshal.PtrToStructure<NativeCredential>(pointer);
            if (credential.BlobSize == 0 || credential.BlobSize > MaximumOutputLength || credential.BlobSize % sizeof(char) != 0)
            {
                throw new InvalidOperationException(FailureMessage);
            }

            var bytes = new byte[credential.BlobSize];
            try
            {
                Marshal.Copy(credential.Blob, bytes, 0, bytes.Length);
                return Encoding.Unicode.GetString(bytes);
            }
            finally
            {
                Array.Clear(bytes);
            }
        }
        finally
        {
            NativeMethods.CredFree(pointer);
        }
    }

    /// <summary>The native CREDENTIALW layout.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeCredential
    {
        /// <summary>Gets or sets the credential flags.</summary>
        internal uint Flags { get; set; }

        /// <summary>Gets or sets the credential type.</summary>
        internal uint Type { get; set; }

        /// <summary>Gets or sets the target name.</summary>
        internal nint TargetName { get; set; }

        /// <summary>Gets or sets the display comment.</summary>
        internal nint Comment { get; set; }

        /// <summary>Gets or sets the last write timestamp.</summary>
        internal long LastWritten { get; set; }

        /// <summary>Gets or sets the password byte count.</summary>
        internal uint BlobSize { get; set; }

        /// <summary>Gets or sets the password bytes.</summary>
        internal nint Blob { get; set; }

        /// <summary>Gets or sets the persistence mode.</summary>
        internal uint Persist { get; set; }

        /// <summary>Gets or sets the attribute count.</summary>
        internal uint AttributeCount { get; set; }

        /// <summary>Gets or sets the attributes.</summary>
        internal nint Attributes { get; set; }

        /// <summary>Gets or sets the target alias.</summary>
        internal nint TargetAlias { get; set; }

        /// <summary>Gets or sets the user name.</summary>
        internal nint UserName { get; set; }
    }

    /// <summary>The Windows credential native boundary.</summary>
    private static partial class NativeMethods
    {
        /// <summary>Reads an existing credential without prompting.</summary>
        /// <param name="target">The target name.</param>
        /// <param name="type">The credential type.</param>
        /// <param name="flags">The reserved flags.</param>
        /// <param name="credential">The allocated native credential.</param>
        /// <returns>Whether the credential exists.</returns>
        [LibraryImport(CredentialLibrary, EntryPoint = "CredReadW", StringMarshalling = StringMarshalling.Utf16)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool CredRead(string target, uint type, uint flags, out nint credential);

        /// <summary>Releases a credential allocated by Windows.</summary>
        /// <param name="credential">The native credential.</param>
        [LibraryImport(CredentialLibrary)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static partial void CredFree(nint credential);
    }
}
