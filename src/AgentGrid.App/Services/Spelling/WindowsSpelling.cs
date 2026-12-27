// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Runtime.Versioning;

namespace AgentGrid.App.Services;

/// <summary>Uses the spell checker of Windows.</summary>
/// <param name="factory">Creates a checker for each language.</param>
[SupportedOSPlatform("windows")]
internal sealed partial class WindowsSpelling(WindowsSpelling.IFactory factory) : ISpellingSource
{
    /// <summary>Runs the checker inside this program.</summary>
    private const int InProcess = 1;

    /// <summary>The longest name of a language.</summary>
    private const int NameLength = 85;

    /// <summary>Asks for the name of a language in the user's own language.</summary>
    private const int DisplayName = 2;

    /// <summary>The most suggestions to read.</summary>
    private const int MaxSuggestions = 8;

    /// <summary>Lists texts.</summary>
    [GeneratedComInterface]
    [Guid("00000101-0000-0000-C000-000000000046")]
    internal partial interface ITexts
    {
        /// <summary>Gets the next text.</summary>
        /// <param name="count">Always one.</param>
        /// <param name="text">The text.</param>
        /// <param name="fetched">How many there are.</param>
        /// <returns>Zero when there is one.</returns>
        [PreserveSig]
        int Next(int count, out nint text, out int fetched);
    }

    /// <summary>Lists mistakes.</summary>
    [GeneratedComInterface]
    [Guid("803E3BD4-2828-4410-8290-418D1D73C762")]
    internal partial interface IMistakes
    {
        /// <summary>Gets the next mistake.</summary>
        /// <param name="mistake">The mistake.</param>
        /// <returns>Zero when there is one.</returns>
        [PreserveSig]
        int Next(out nint mistake);
    }

    /// <summary>Checks one language.</summary>
    [GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
    [Guid("B6FD0B71-E2BC-4653-8D05-F197E412770B")]
    internal partial interface IChecker
    {
        /// <summary>Gets the language.</summary>
        /// <returns>The language.</returns>
        string GetLanguage();

        /// <summary>Finds the mistakes of a text.</summary>
        /// <param name="text">The text.</param>
        /// <returns>The mistakes.</returns>
        IMistakes Check(string text);

        /// <summary>Finds words that the user may have meant.</summary>
        /// <param name="word">The word.</param>
        /// <returns>The words.</returns>
        ITexts Suggest(string word);
    }

    /// <summary>Creates checkers.</summary>
    [GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
    [Guid("8E018A9D-2415-4677-BF08-794EA61F94BB")]
    internal partial interface IFactory
    {
        /// <summary>Lists the languages.</summary>
        /// <returns>The languages.</returns>
        ITexts GetLanguages();

        /// <summary>Checks whether there is a language.</summary>
        /// <param name="language">The language.</param>
        /// <param name="isKnown">Not zero when there is.</param>
        /// <returns>Zero on success.</returns>
        [PreserveSig]
        int IsSupported(string language, out int isKnown);

        /// <summary>Creates the checker for a language.</summary>
        /// <param name="language">The language.</param>
        /// <returns>The checker.</returns>
        IChecker Create(string language);
    }

    /// <inheritdoc/>
    public string[] Languages
    {
        get
        {
            var languages = new List<string>();
            Read(factory.GetLanguages(), languages, int.MaxValue);
            return [.. languages];
        }
    }

    /// <inheritdoc/>
    public string Preferred
    {
        get
        {
            Span<char> name = stackalloc char[NameLength];
            var length = NativeMethods.GetUserDefaultLocaleName(ref name[0], name.Length);
            return length > 1 ? name[..(length - 1)].ToString() : string.Empty;
        }
    }

    /// <inheritdoc/>
    public string Describe(string language)
    {
        Span<char> name = stackalloc char[NameLength];
        var length = NativeMethods.GetLocaleInfoEx(language, DisplayName, ref name[0], name.Length);
        return length > 1 ? name[..(length - 1)].ToString() : language;
    }

    /// <inheritdoc/>
    public ISpellingDictionary? Open(string language)
    {
        try
        {
            return new Dictionary(factory.Create(language));
        }
        catch (Exception exception) when (exception is COMException or ArgumentException)
        {
            // The language was removed from Windows.
            return null;
        }
    }

    /// <summary>Connects to the spell checker.</summary>
    /// <returns>The spell checker, or <see langword="null"/> when this Windows has none.</returns>
    internal static WindowsSpelling? TryCreate()
    {
        var program = new Guid("7AB36653-1796-484B-BDFA-E74F1DB7C1DC");
        return NativeMethods.CoCreateInstance(program, 0, InProcess, typeof(IFactory).GUID, out var factory) == 0 && factory is not null ? new(factory) : null;
    }

    /// <summary>Reads a list of texts.</summary>
    /// <param name="list">The list.</param>
    /// <param name="texts">Receives the texts.</param>
    /// <param name="limit">The most texts to read.</param>
    private static void Read(ITexts list, List<string> texts, int limit)
    {
        while (texts.Count < limit && list.Next(1, out var text, out _) == 0)
        {
            texts.Add(Marshal.PtrToStringUni(text) ?? string.Empty);
            Marshal.FreeCoTaskMem(text);
        }
    }

    /// <summary>Holds the calls into Windows.</summary>
    private static partial class NativeMethods
    {
        /// <summary>Creates a part of Windows.</summary>
        /// <param name="program">The part.</param>
        /// <param name="outer">Not used.</param>
        /// <param name="context">Where it runs.</param>
        /// <param name="kind">The way to talk to it.</param>
        /// <param name="factory">The part.</param>
        /// <returns>Zero on success.</returns>
        [LibraryImport("ole32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static partial int CoCreateInstance(in Guid program, nint outer, int context, in Guid kind, out IFactory? factory);

        /// <summary>Gets the language of the user.</summary>
        /// <param name="name">The first character of the memory for its name.</param>
        /// <param name="length">The length of that memory.</param>
        /// <returns>The length of the name with its end, or zero.</returns>
        [LibraryImport("kernel32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static partial int GetUserDefaultLocaleName(ref char name, int length);

        /// <summary>Gets something about a language.</summary>
        /// <param name="language">The language.</param>
        /// <param name="kind">What to get.</param>
        /// <param name="text">The first character of the memory for the answer.</param>
        /// <param name="length">The length of that memory.</param>
        /// <returns>The length of the answer with its end, or zero.</returns>
        [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static partial int GetLocaleInfoEx(string language, int kind, ref char text, int length);
    }

    /// <summary>Knows the words of one language.</summary>
    /// <param name="checker">The checker of Windows.</param>
    private sealed class Dictionary(IChecker checker) : ISpellingDictionary
    {
        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Dispose() => ((object)checker as ComObject)?.FinalRelease();

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool IsRight(string word)
        {
            if (checker.Check(word).Next(out var mistake) != 0)
            {
                return true;
            }

            _ = Marshal.Release(mistake);
            return false;
        }

        /// <inheritdoc/>
        public string[] Suggest(string word)
        {
            var words = new List<string>();
            Read(checker.Suggest(word), words, MaxSuggestions);
            return [.. words];
        }
    }
}
