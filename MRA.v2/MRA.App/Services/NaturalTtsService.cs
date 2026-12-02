using System.Text.RegularExpressions;
using MRA.Core.Storage;

namespace MRA.App.Services;

public enum TtsPlaybackState
{
    Stopped,
    Playing,
    Paused
}

/// <summary>
/// Cross-platform natural TTS engine with Markdown/LaTeX cleanup, automatic neural/natural
/// voice selection, sentence-level Pause/Resume/Skip/Stop, and persistent voice preference.
/// </summary>
public sealed class NaturalTtsService
{
    private readonly MraDatabase _db;
    private readonly List<string> _sentences = [];
    private List<Locale> _cachedLocales = [];
    private Locale? _selectedLocale;
    private CancellationTokenSource? _cts;
    private int _currentIndex;
    private float _pitch = 1.0f;

    public NaturalTtsService(MraDatabase db) => _db = db;

    public TtsPlaybackState State { get; private set; } = TtsPlaybackState.Stopped;
    public int CurrentSentenceIndex => _currentIndex;
    public int TotalSentences => _sentences.Count;
    public string CurrentVoiceName => _selectedLocale?.Name ?? "System Default";
    public string CurrentTitle { get; private set; } = "";

    public event Action? StateChanged;

    public async Task<IReadOnlyList<Locale>> GetAvailableVoicesAsync()
    {
        if (_cachedLocales.Count == 0)
        {
            try
            {
                var locales = await TextToSpeech.Default.GetLocalesAsync();
                _cachedLocales = locales
                    .OrderByDescending(ScoreVoiceQuality)
                    .ThenBy(l => l.Name)
                    .ToList();
            }
            catch
            {
                _cachedLocales = [];
            }
        }
        return _cachedLocales;
    }

    public void SelectVoice(Locale locale)
    {
        _selectedLocale = locale;
        _ = _db.SetSettingAsync("tts.voice_name", locale.Name ?? "");
        StateChanged?.Invoke();
    }

    public async Task SpeakAsync(string rawText, string title = "Read Aloud")
    {
        Stop();

        var cleaned = CleanForSpeech(rawText);
        if (string.IsNullOrWhiteSpace(cleaned)) return;

        _sentences.Clear();
        _sentences.AddRange(SplitIntoSentences(cleaned));
        if (_sentences.Count == 0) return;

        CurrentTitle = title;
        _currentIndex = 0;

        if (_selectedLocale is null)
            await SelectBestNaturalVoiceAsync();

        StartPlaybackLoop();
    }

    public void Pause()
    {
        if (State != TtsPlaybackState.Playing) return;
        State = TtsPlaybackState.Paused;
        CancelCurrentUtterance();
        StateChanged?.Invoke();
    }

    public void Resume()
    {
        if (State != TtsPlaybackState.Paused || _sentences.Count == 0) return;
        StartPlaybackLoop();
    }

    public void TogglePauseResume()
    {
        if (State == TtsPlaybackState.Playing) Pause();
        else if (State == TtsPlaybackState.Paused) Resume();
    }

    public void SkipNext()
    {
        if (_sentences.Count == 0) return;
        if (_currentIndex < _sentences.Count - 1)
        {
            _currentIndex++;
            if (State == TtsPlaybackState.Playing)
            {
                CancelCurrentUtterance();
                StartPlaybackLoop();
            }
            else StateChanged?.Invoke();
        }
    }

    public void SkipPrevious()
    {
        if (_sentences.Count == 0) return;
        if (_currentIndex > 0)
        {
            _currentIndex--;
            if (State == TtsPlaybackState.Playing)
            {
                CancelCurrentUtterance();
                StartPlaybackLoop();
            }
            else StateChanged?.Invoke();
        }
    }

    public void Stop()
    {
        CancelCurrentUtterance();
        _sentences.Clear();
        _currentIndex = 0;
        State = TtsPlaybackState.Stopped;
        StateChanged?.Invoke();
    }

    private void CancelCurrentUtterance()
    {
        try
        {
            _cts?.Cancel();
            _cts?.Dispose();
        }
        catch { }
        _cts = null;
    }

    private void StartPlaybackLoop()
    {
        CancelCurrentUtterance();
        var cts = new CancellationTokenSource();
        _cts = cts;
        State = TtsPlaybackState.Playing;
        StateChanged?.Invoke();

        _ = Task.Run(async () =>
        {
            try
            {
                while (_currentIndex < _sentences.Count && !cts.Token.IsCancellationRequested)
                {
                    var sentence = _sentences[_currentIndex];
                    StateChanged?.Invoke();

                    var options = new SpeechOptions
                    {
                        Locale = _selectedLocale,
                        Pitch = _pitch,
                        Volume = 1.0f
                    };

                    await TextToSpeech.Default.SpeakAsync(sentence, options, cts.Token);
                    if (cts.Token.IsCancellationRequested) break;

                    _currentIndex++;
                    if (_currentIndex < _sentences.Count)
                        await Task.Delay(140, cts.Token); // Natural breathing pause between sentences
                }

                if (!cts.Token.IsCancellationRequested)
                {
                    State = TtsPlaybackState.Stopped;
                    _currentIndex = 0;
                    StateChanged?.Invoke();
                }
            }
            catch (OperationCanceledException)
            {
                // Expected on Pause/Stop/Skip
            }
            catch
            {
                State = TtsPlaybackState.Stopped;
                StateChanged?.Invoke();
            }
        });
    }

    private async Task SelectBestNaturalVoiceAsync()
    {
        var voices = await GetAvailableVoicesAsync();
        if (voices.Count == 0) return;

        var savedName = await _db.GetSettingAsync("tts.voice_name");
        if (!string.IsNullOrWhiteSpace(savedName))
        {
            var saved = voices.FirstOrDefault(v => string.Equals(v.Name, savedName, StringComparison.OrdinalIgnoreCase));
            if (saved is not null)
            {
                _selectedLocale = saved;
                return;
            }
        }
        _selectedLocale = voices[0];
    }

    private static int ScoreVoiceQuality(Locale locale)
    {
        int score = 0;
        var name = (locale.Name ?? "").ToLowerInvariant();
        var lang = (locale.Language ?? "").ToLowerInvariant();

        // Prefer English (or current UI culture) first
        var uiLang = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.ToLowerInvariant();
        if (lang.StartsWith(uiLang)) score += 30;
        else if (lang.StartsWith("en")) score += 20;

        // Strongly prefer neural / natural / enhanced voices over legacy robotic SAPI voices
        if (name.Contains("natural") || name.Contains("neural") || name.Contains("wavenet")) score += 100;
        if (name.Contains("enhanced") || name.Contains("premium") || name.Contains("online")) score += 60;
        if (name.Contains("aria") || name.Contains("jenny") || name.Contains("guy") || name.Contains("emma") ||
            name.Contains("brian") || name.Contains("ava") || name.Contains("andrew") || name.Contains("sonia") ||
            name.Contains("ryan") || name.Contains("libby") || name.Contains("clara")) score += 50;
        if (name.Contains("google")) score += 35;

        // Penalize robotic legacy voices if better ones exist
        if (name.Contains("david") || name.Contains("zira") || name.Contains("mark") || name.Contains("hazel")) score -= 10;

        return score;
    }

    private static string CleanForSpeech(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";

        var s = raw;
        // Remove fenced code blocks
        s = Regex.Replace(s, @"```[\s\S]*?```", " (code block omitted). ");
        // Replace markdown links [text](url) with text
        s = Regex.Replace(s, @"\[([^\]]+)\]\([^\)]+\)", "$1");
        // Strip raw URLs
        s = Regex.Replace(s, @"https?://\S+", "");
        // Strip table separator lines (|---|---|)
        s = Regex.Replace(s, @"^\s*\|[\s:\-\|]+\|\s*$", "", RegexOptions.Multiline);
        // Convert pipe table cells to comma-separated speech
        s = s.Replace("|", ", ");
        // Strip markdown formatting symbols (#, *, _, `, >)
        s = Regex.Replace(s, @"[#*_`>~]+", " ");
        // Strip LaTeX delimiters
        s = s.Replace("$$", " ").Replace("$", " ").Replace("\\(", " ").Replace("\\)", " ");
        // Collapse whitespace
        s = Regex.Replace(s, @"\s+", " ").Trim();
        return s;
    }

    private static List<string> SplitIntoSentences(string text)
    {
        var rawParts = Regex.Split(text, @"(?<=[\.!\?])\s+");
        var result = new List<string>();
        foreach (var part in rawParts)
        {
            var trimmed = part.Trim();
            if (string.IsNullOrWhiteSpace(trimmed)) continue;

            // Break very long sentences at commas/semicolons so Pause responds immediately
            if (trimmed.Length > 240)
            {
                var subParts = Regex.Split(trimmed, @"(?<=[,;:])\s+");
                var buf = "";
                foreach (var sp in subParts)
                {
                    if (buf.Length + sp.Length > 200 && buf.Length > 0)
                    {
                        result.Add(buf.Trim());
                        buf = sp;
                    }
                    else buf = string.IsNullOrEmpty(buf) ? sp : $"{buf} {sp}";
                }
                if (!string.IsNullOrWhiteSpace(buf)) result.Add(buf.Trim());
            }
            else
            {
                result.Add(trimmed);
            }
        }
        return result;
    }
}
