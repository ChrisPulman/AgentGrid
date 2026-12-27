// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace AgentGrid.App.Services;

/// <summary>Uses Hunspell, the spell checker of Linux desktops, with the dictionaries that are installed.</summary>
/// <param name="files">The word lists by their language.</param>
/// <param name="preferred">The language of the user.</param>
internal sealed partial class HunspellSpelling(SortedDictionary<string, string> files, string preferred) : ISpellingSource
{
    /// <summary>The end of the name of a word list.</summary>
    private const string ListEnd = ".dic";

    /// <summary>The end of the name of the rules that belong to it.</summary>
    private const string RulesEnd = ".aff";

    /// <summary>The names of the library, the newest first.</summary>
    private static readonly string[] _libraries = ["libhunspell-1.7.so.0", "libhunspell-1.6.so.0", "libhunspell.so"];

    /// <summary>The library, or zero until it was found. It can be installed while the program runs.</summary>
    private static nint _library;

    /// <summary>Gets the folders with dictionaries.</summary>
    public static string[] Folders { get; } = ["/usr/share/hunspell", "/usr/share/myspell", "/usr/share/myspell/dicts", "/usr/local/share/hunspell"];

    /// <inheritdoc/>
    public string[] Languages => [.. files.Keys];

    /// <inheritdoc/>
    public string Preferred => preferred;

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public string Describe(string language) => language;

    /// <inheritdoc/>
    public ISpellingDictionary? Open(string language)
    {
        if (!files.TryGetValue(language, out var list))
        {
            return null;
        }

        var handle = NativeMethods.Create(Path.ChangeExtension(list, RulesEnd), list);
        if (!handle.IsInvalid)
        {
            return new Dictionary(handle);
        }

        handle.Dispose();
        return null;
    }

    /// <summary>Finds the library and the dictionaries.</summary>
    /// <param name="folders">The folders with dictionaries.</param>
    /// <param name="preferred">The language of the user.</param>
    /// <returns>The spell checker, or <see langword="null"/> when it is not installed.</returns>
    internal static HunspellSpelling? TryCreate(string[] folders, string preferred)
    {
        var files = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in folders)
        {
            foreach (var file in Directory.Exists(folder) ? Directory.GetFiles(folder, $"*{ListEnd}") : [])
            {
                // Rules for hyphens have no such partner.
                if (File.Exists(Path.ChangeExtension(file, RulesEnd)))
                {
                    _ = files.TryAdd(Path.GetFileNameWithoutExtension(file).Replace('_', '-'), file);
                }
            }
        }

        return files.Count > 0 && FindLibrary() != 0 ? new(files, preferred) : null;
    }

    /// <summary>Finds the library and uses it for all calls. Its file has another name in each version.</summary>
    /// <returns>The library, or zero.</returns>
    private static nint FindLibrary()
    {
        for (var index = 0; index < _libraries.Length && _library == 0; index++)
        {
            if (!NativeLibrary.TryLoad(_libraries[index], out var library))
            {
                continue;
            }

            _library = library;
            NativeLibrary.SetDllImportResolver(typeof(HunspellSpelling).Assembly, Resolve);
        }

        return _library;
    }

    /// <summary>Finds the library for a call.</summary>
    /// <param name="name">The name in the call.</param>
    /// <param name="assembly">This program.</param>
    /// <param name="paths">Where to look.</param>
    /// <returns>The library, or zero to look in the usual way.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static nint Resolve(string name, Assembly assembly, DllImportSearchPath? paths) => name == NativeMethods.Library ? _library : 0;

    /// <summary>Holds the calls into Hunspell.</summary>
    private static partial class NativeMethods
    {
        /// <summary>The name of the library in the calls.</summary>
        internal const string Library = "hunspell";

        /// <summary>Opens a dictionary.</summary>
        /// <param name="rules">The file with the rules.</param>
        /// <param name="words">The file with the words.</param>
        /// <returns>The dictionary.</returns>
        [LibraryImport(Library, EntryPoint = "Hunspell_create", StringMarshalling = StringMarshalling.Utf8)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        internal static partial Handle Create(string rules, string words);

        /// <summary>Closes a dictionary.</summary>
        /// <param name="dictionary">The dictionary.</param>
        [LibraryImport(Library, EntryPoint = "Hunspell_destroy")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        internal static partial void Destroy(nint dictionary);

        /// <summary>Gets how a dictionary writes its letters.</summary>
        /// <param name="dictionary">The dictionary.</param>
        /// <returns>The name of the encoding.</returns>
        [LibraryImport(Library, EntryPoint = "Hunspell_get_dic_encoding")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        internal static partial nint GetEncoding(Handle dictionary);

        /// <summary>Checks a word.</summary>
        /// <param name="dictionary">The dictionary.</param>
        /// <param name="word">The word with an end.</param>
        /// <returns>Not zero when it is right.</returns>
        [LibraryImport(Library, EntryPoint = "Hunspell_spell")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        internal static partial int Check(Handle dictionary, [In] byte[] word);

        /// <summary>Finds words that the user may have meant.</summary>
        /// <param name="dictionary">The dictionary.</param>
        /// <param name="list">The words.</param>
        /// <param name="word">The word with an end.</param>
        /// <returns>How many there are.</returns>
        [LibraryImport(Library, EntryPoint = "Hunspell_suggest")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        internal static partial int Suggest(Handle dictionary, out nint list, [In] byte[] word);

        /// <summary>Lets go of a list of words.</summary>
        /// <param name="dictionary">The dictionary.</param>
        /// <param name="list">The words.</param>
        /// <param name="count">How many there are.</param>
        [LibraryImport(Library, EntryPoint = "Hunspell_free_list")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        internal static partial void Free(Handle dictionary, ref nint list, int count);
    }

    /// <summary>Is an open dictionary of the library.</summary>
    private sealed class Handle : SafeHandle
    {
        /// <summary>Initializes a new instance of the <see cref="Handle"/> class.</summary>
        public Handle()
            : base(0, ownsHandle: true)
        {
        }

        /// <inheritdoc/>
        public override bool IsInvalid => handle == 0;

        /// <inheritdoc/>
        protected override bool ReleaseHandle()
        {
            NativeMethods.Destroy(handle);
            return true;
        }
    }

    /// <summary>Knows the words of one language.</summary>
    /// <param name="handle">The dictionary.</param>
    private sealed class Dictionary(Handle handle) : ISpellingDictionary
    {
        /// <summary>The start of the names that Hunspell writes in its own way, as in ISO8859-15.</summary>
        private const string OwnName = "ISO8859";

        /// <summary>How the dictionary writes its letters.</summary>
        private readonly Encoding _encoding = FindEncoding(Marshal.PtrToStringUTF8(NativeMethods.GetEncoding(handle)) ?? string.Empty);

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Dispose() => handle.Dispose();

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool IsRight(string word) => NativeMethods.Check(handle, Encode(word)) != 0;

        /// <inheritdoc/>
        public unsafe string[] Suggest(string word)
        {
            var count = NativeMethods.Suggest(handle, out var list, Encode(word));
            var words = new string[Math.Max(count, 0)];
            for (var index = 0; index < words.Length; index++)
            {
                words[index] = _encoding.GetString(MemoryMarshal.CreateReadOnlySpanFromNullTerminated(((byte**)list)[index]));
            }

            if (list != 0)
            {
                NativeMethods.Free(handle, ref list, words.Length);
            }

            return words;
        }

        /// <summary>Finds how a dictionary writes its letters.</summary>
        /// <param name="name">The name of the encoding.</param>
        /// <returns>The encoding.</returns>
        private static Encoding FindEncoding(string name)
        {
            try
            {
                var known = name.StartsWith(OwnName, StringComparison.OrdinalIgnoreCase) ? $"iso-8859{name[OwnName.Length..]}" : name;
                return CodePagesEncodingProvider.Instance.GetEncoding(known) ?? Encoding.GetEncoding(known);
            }
            catch (ArgumentException)
            {
                return Encoding.UTF8;
            }
        }

        /// <summary>Writes a word as the dictionary does.</summary>
        /// <param name="word">The word.</param>
        /// <returns>The bytes with an end.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private byte[] Encode(string word) => _encoding.GetBytes($"{word.Replace('’', '\'')}\0");
    }
}
