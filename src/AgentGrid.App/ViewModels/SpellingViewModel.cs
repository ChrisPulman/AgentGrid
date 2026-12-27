// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;

namespace AgentGrid.App.ViewModels;

/// <summary>Checks what the user writes for spelling.</summary>
/// <param name="settings">What the user wants.</param>
/// <param name="save">Remembers it.</param>
internal sealed class SpellingViewModel(SpellingSettings settings, Action<SpellingSettings> save) : ViewModel
{
    /// <summary>The most words to remember.</summary>
    private const int MaxKnown = 20_000;

    /// <summary>The most suggestions to show.</summary>
    private const int MaxSuggestions = 5;

    /// <summary>What was found out about words.</summary>
    private readonly Dictionary<string, bool> _known = [with(StringComparer.Ordinal)];

    /// <summary>The words that the user has added.</summary>
    private readonly HashSet<string> _own = new(settings.Words, StringComparer.OrdinalIgnoreCase);

    /// <summary>What the user wants.</summary>
    private SpellingSettings _settings = settings;

    /// <summary>The open dictionaries, once they were needed.</summary>
    private List<ISpellingDictionary>? _dictionaries;

    /// <summary>Finds dictionaries.</summary>
    private Func<ISpellingSource?> _find = static () => null;

    /// <summary>Says how to get dictionaries.</summary>
    private Func<string> _explain = static () => string.Empty;

    /// <summary>The dictionaries of this computer, once they were needed.</summary>
    private ISpellingSource? _source;

    /// <summary>Gets a value indicating whether the text is checked.</summary>
    public bool IsOn => _settings.IsOn;

    /// <summary>Gets a value indicating whether this computer has a dictionary.</summary>
    public bool IsAvailable => Load().Count > 0;

    /// <summary>Gets how to get dictionaries, or an empty string when nothing is missing.</summary>
    public string Advice
    {
        get;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private set => Set(ref field, value);
    } = string.Empty;

    /// <summary>Gets or sets what to do when a text has to be checked again.</summary>
    internal Action OnChanged { get; set; } = static () => { };

    /// <summary>Sets where the dictionaries come from. They are only opened when there is a text to check.</summary>
    /// <param name="find">Finds them.</param>
    /// <param name="explain">Says how to get them when there are none.</param>
    internal void Use(Func<ISpellingSource?> find, Func<string>? explain = null)
    {
        _find = find;
        _explain = explain ?? _explain;
        Close();
        OnChanged();
    }

    /// <summary>Looks whether dictionaries are missing. The user may have installed them since the last look.</summary>
    internal void Check()
    {
        if (!IsAvailable)
        {
            _source = null;
            Close();
        }

        var isMissing = !IsAvailable;
        if (!isMissing && Advice.Length > 0)
        {
            OnChanged();
        }

        Advice = isMissing ? _explain() : string.Empty;
    }

    /// <summary>Turns the check on or off.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Toggle() => Change(_settings with { IsOn = !_settings.IsOn });

    /// <summary>Lists the languages of this computer.</summary>
    /// <returns>The languages.</returns>
    internal List<SpellingLanguageViewModel> ListLanguages()
    {
        _ = Load();
        var languages = new List<SpellingLanguageViewModel>();
        if (_source is not null)
        {
            var picked = FindPicked(_source);
            foreach (var language in _source.Languages)
            {
                languages.Add(new(language, _source.Describe(language), picked.Contains(language, StringComparer.OrdinalIgnoreCase)));
            }
        }

        languages.Sort(static (left, right) => StringComparer.OrdinalIgnoreCase.Compare(left.Name, right.Name));
        return languages;
    }

    /// <summary>Uses a language or stops using it. One always stays.</summary>
    /// <param name="language">The language.</param>
    internal void Switch(string language)
    {
        if (_source is null)
        {
            return;
        }

        var picked = FindPicked(_source);
        var changed = Array.FindAll(picked, item => !item.Equals(language, StringComparison.OrdinalIgnoreCase));
        if (changed.Length == picked.Length)
        {
            changed = [.. picked, language];
        }

        if (changed.Length == 0)
        {
            return;
        }

        Close();
        Change(_settings with { Languages = changed });
    }

    /// <summary>Adds a word that is right from now on.</summary>
    /// <param name="word">The word.</param>
    internal void Add(string word)
    {
        if (_own.Add(word))
        {
            Change(_settings with { Words = [.. _settings.Words, word] });
        }
    }

    /// <summary>Finds the words that are not spelled right.</summary>
    /// <param name="text">The text.</param>
    /// <param name="caret">Where the user writes, or a negative number. The word there is not complete yet.</param>
    /// <returns>Their places.</returns>
    internal List<WordRange> FindMistakes(string text, int caret)
    {
        if (!_settings.IsOn || text.Length == 0 || !IsAvailable)
        {
            return [];
        }

        var words = WordReader.Read(text);
        _ = words.RemoveAll(word => word.End == caret || IsRight(text.Substring(word.Start, word.Length)));
        return words;
    }

    /// <summary>Finds words that the user may have meant.</summary>
    /// <param name="word">The word.</param>
    /// <returns>The words, the most likely one first.</returns>
    internal List<string> Suggest(string word)
    {
        var words = new List<string>();
        foreach (var dictionary in Load())
        {
            foreach (var suggestion in dictionary.Suggest(word))
            {
                if (words.Count < MaxSuggestions && !words.Contains(suggestion))
                {
                    words.Add(suggestion);
                }
            }
        }

        return words;
    }

    /// <summary>Finds the languages to use: the ones that the user has chosen, or the one that fits the user best.</summary>
    /// <param name="source">The dictionaries of this computer.</param>
    /// <returns>The languages.</returns>
    private string[] FindPicked(ISpellingSource source)
    {
        var known = source.Languages;
        var chosen = Array.FindAll(_settings.Languages, language => known.Contains(language, StringComparer.OrdinalIgnoreCase));
        if (chosen.Length > 0 || known.Length == 0)
        {
            return chosen;
        }

        var preferred = source.Preferred;
        var family = preferred.Split('-')[0];
        var best = Array.Find(known, language => language.Equals(preferred, StringComparison.OrdinalIgnoreCase))
            ?? Array.Find(known, language => family.Length > 0 && language.Split('-')[0].Equals(family, StringComparison.OrdinalIgnoreCase))
            ?? Array.Find(known, static language => language.StartsWith("en", StringComparison.OrdinalIgnoreCase));
        return best is null ? [] : [best];
    }

    /// <summary>Checks a word.</summary>
    /// <param name="word">The word.</param>
    /// <returns>Whether one of the languages or the user knows it.</returns>
    private bool IsRight(string word)
    {
        if (_own.Contains(word) || _known.GetValueOrDefault(word))
        {
            return true;
        }

        if (_known.ContainsKey(word))
        {
            return false;
        }

        if (_known.Count > MaxKnown)
        {
            _known.Clear();
        }

        var isRight = Load().Exists(dictionary => dictionary.IsRight(word));
        _known[word] = isRight;
        return isRight;
    }

    /// <summary>Gets the dictionaries, and opens them when they were not needed before.</summary>
    /// <returns>The dictionaries.</returns>
    private List<ISpellingDictionary> Load() => _dictionaries ??= OpenAll();

    /// <summary>Opens the dictionaries of the languages.</summary>
    /// <returns>The dictionaries.</returns>
    private List<ISpellingDictionary> OpenAll()
    {
        var dictionaries = new List<ISpellingDictionary>();
        _source ??= _find();
        foreach (var language in _source is null ? [] : FindPicked(_source))
        {
            if (_source?.Open(language) is { } dictionary)
            {
                dictionaries.Add(dictionary);
            }
        }

        return dictionaries;
    }

    /// <summary>Closes the dictionaries.</summary>
    private void Close()
    {
        foreach (var dictionary in _dictionaries ?? [])
        {
            dictionary.Dispose();
        }

        _dictionaries = null;
        _known.Clear();
    }

    /// <summary>Takes over what the user wants.</summary>
    /// <param name="changed">What the user wants.</param>
    private void Change(SpellingSettings changed)
    {
        _settings = changed;
        save(changed);
        Raise(nameof(IsOn));
        OnChanged();
    }
}
