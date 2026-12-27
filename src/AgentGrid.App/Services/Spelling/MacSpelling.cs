// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace AgentGrid.App.Services;

/// <summary>Uses the spell checker of macOS.</summary>
[SupportedOSPlatform("macos")]
internal sealed partial class MacSpelling : ISpellingSource
{
    /// <summary>The spell checker.</summary>
    private readonly nint _checker;

    /// <summary>Initializes a new instance of the <see cref="MacSpelling"/> class.</summary>
    /// <param name="checker">The spell checker.</param>
    private MacSpelling(nint checker) => _checker = checker;

    /// <inheritdoc/>
    public string[] Languages => Pooled(() => ReadList(NativeMethods.Ask(_checker, NativeMethods.Name("availableLanguages")), static text => text.Replace('_', '-')));

    /// <inheritdoc/>
    public string Preferred => Pooled(() => ReadText(NativeMethods.Ask(_checker, NativeMethods.Name("language"))).Replace('_', '-'));

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public string Describe(string language) => language;

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ISpellingDictionary? Open(string language) => new Dictionary(_checker, language.Replace('-', '_'));

    /// <summary>Connects to the spell checker.</summary>
    /// <returns>The spell checker, or <see langword="null"/> when there is none.</returns>
    internal static MacSpelling? TryCreate()
    {
        if (!NativeLibrary.TryLoad("/System/Library/Frameworks/AppKit.framework/AppKit", out _))
        {
            return null;
        }

        var kind = NativeMethods.GetClass("NSSpellChecker");
        var checker = kind == 0 ? 0 : Pooled(() => NativeMethods.Ask(kind, NativeMethods.Name("sharedSpellChecker")));
        return checker == 0 ? null : new(checker);
    }

    /// <summary>Lets go of everything that macOS creates during some work.</summary>
    /// <typeparam name="T">The kind of result.</typeparam>
    /// <param name="work">The work.</param>
    /// <returns>Its result.</returns>
    private static T Pooled<T>(Func<T> work)
    {
        var pool = NativeMethods.PushPool();
        try
        {
            return work();
        }
        finally
        {
            NativeMethods.PopPool(pool);
        }
    }

    /// <summary>Creates a text of macOS.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The text, which lives as long as the current pool.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static nint CreateText(string text) => NativeMethods.Ask(NativeMethods.GetClass("NSString"), NativeMethods.Name("stringWithUTF8String:"), text);

    /// <summary>Reads a text of macOS.</summary>
    /// <param name="text">The text of macOS.</param>
    /// <returns>The same text for .NET.</returns>
    private static string ReadText(nint text) => (text == 0 ? null : Marshal.PtrToStringUTF8(NativeMethods.Ask(text, NativeMethods.Name("UTF8String")))) ?? string.Empty;

    /// <summary>Reads a list of texts.</summary>
    /// <param name="list">The list.</param>
    /// <param name="change">Changes each text.</param>
    /// <returns>The texts.</returns>
    private static string[] ReadList(nint list, Func<string, string> change)
    {
        var texts = new string[list == 0 ? 0 : (int)NativeMethods.Ask(list, NativeMethods.Name("count"))];
        for (var index = 0; index < texts.Length; index++)
        {
            texts[index] = change(ReadText(NativeMethods.Ask(list, NativeMethods.Name("objectAtIndex:"), index)));
        }

        return texts;
    }

    /// <summary>Is a place in a text as macOS writes it.</summary>
    /// <param name="Start">Where it starts.</param>
    /// <param name="Length">Its length.</param>
    private readonly record struct TextRange(long Start, long Length);

    /// <summary>Holds the calls into macOS.</summary>
    private static partial class NativeMethods
    {
        /// <summary>The library that talks to the parts of macOS.</summary>
        private const string Runtime = "/usr/lib/libobjc.A.dylib";

        /// <summary>The call that sends a message.</summary>
        private const string Send = "objc_msgSend";

        /// <summary>Finds a kind of part.</summary>
        /// <param name="name">Its name.</param>
        /// <returns>The kind, or zero.</returns>
        [LibraryImport(Runtime, EntryPoint = "objc_getClass", StringMarshalling = StringMarshalling.Utf8)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        internal static partial nint GetClass(string name);

        /// <summary>Finds the number of a message.</summary>
        /// <param name="name">Its name.</param>
        /// <returns>The number.</returns>
        [LibraryImport(Runtime, EntryPoint = "sel_registerName", StringMarshalling = StringMarshalling.Utf8)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        internal static partial nint Name(string name);

        /// <summary>Begins to remember what macOS creates.</summary>
        /// <returns>What ends it.</returns>
        [LibraryImport(Runtime, EntryPoint = "objc_autoreleasePoolPush")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        internal static partial nint PushPool();

        /// <summary>Lets go of what macOS has created.</summary>
        /// <param name="pool">What began it.</param>
        [LibraryImport(Runtime, EntryPoint = "objc_autoreleasePoolPop")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        internal static partial void PopPool(nint pool);

        /// <summary>Asks a part for something.</summary>
        /// <param name="target">The part.</param>
        /// <param name="message">The message.</param>
        /// <returns>The answer.</returns>
        [LibraryImport(Runtime, EntryPoint = Send)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        internal static partial nint Ask(nint target, nint message);

        /// <summary>Asks a part for something with a number.</summary>
        /// <param name="target">The part.</param>
        /// <param name="message">The message.</param>
        /// <param name="value">The number.</param>
        /// <returns>The answer.</returns>
        [LibraryImport(Runtime, EntryPoint = Send)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        internal static partial nint Ask(nint target, nint message, nint value);

        /// <summary>Asks a part for something with a text.</summary>
        /// <param name="target">The part.</param>
        /// <param name="message">The message.</param>
        /// <param name="value">The text.</param>
        /// <returns>The answer.</returns>
        [LibraryImport(Runtime, EntryPoint = Send, StringMarshalling = StringMarshalling.Utf8)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        internal static partial nint Ask(nint target, nint message, string value);

        /// <summary>Finds the first mistake of a text.</summary>
        /// <param name="target">The spell checker.</param>
        /// <param name="message">The message.</param>
        /// <param name="text">The text.</param>
        /// <param name="start">Where to begin.</param>
        /// <param name="language">The language.</param>
        /// <param name="wraps">Not zero to go on from the start.</param>
        /// <param name="document">Zero for no document.</param>
        /// <param name="count">Zero, because the number of words is not needed.</param>
        /// <returns>The place of the mistake. It has no length when there is none.</returns>
        [LibraryImport(Runtime, EntryPoint = Send)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        internal static partial TextRange FindMistake(nint target, nint message, nint text, nint start, nint language, byte wraps, nint document, nint count);

        /// <summary>Finds words that the user may have meant.</summary>
        /// <param name="target">The spell checker.</param>
        /// <param name="message">The message.</param>
        /// <param name="range">The place of the word.</param>
        /// <param name="text">The text.</param>
        /// <param name="language">The language.</param>
        /// <param name="document">Zero for no document.</param>
        /// <returns>The list.</returns>
        [LibraryImport(Runtime, EntryPoint = Send)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        internal static partial nint FindWords(nint target, nint message, TextRange range, nint text, nint language, nint document);
    }

    /// <summary>Knows the words of one language.</summary>
    /// <param name="checker">The spell checker.</param>
    /// <param name="language">The language.</param>
    private sealed class Dictionary(nint checker, string language) : ISpellingDictionary
    {
        /// <inheritdoc/>
        public void Dispose()
        {
            // The system owns the spell checker.
        }

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool IsRight(string word) => Pooled(() => NativeMethods.FindMistake(
            checker,
            NativeMethods.Name("checkSpellingOfString:startingAt:language:wrap:inSpellDocumentWithTag:wordCount:"),
            CreateText(word),
            0,
            CreateText(language),
            0,
            0,
            0).Length == 0);

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public string[] Suggest(string word) => Pooled(() => ReadList(
            NativeMethods.FindWords(checker, NativeMethods.Name("guessesForWordRange:inString:language:inSpellDocumentWithTag:"), new(0, word.Length), CreateText(word), CreateText(language), 0),
            static text => text));
    }
}
