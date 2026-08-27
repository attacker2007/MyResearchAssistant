using System;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Media.SpeechSynthesis;

namespace MyResearchAssistant.Services
{
    public interface ITextToSpeechService
    {
        Task SpeakTextAsync(string text);
        void Stop();
        void Pause();
        void Resume();
        bool IsPlaying { get; }
        event EventHandler<bool>? PlayStateChanged;
    }

    public class TextToSpeechService : ITextToSpeechService, IDisposable
    {
        private readonly ILogger<TextToSpeechService> _logger;
        private SpeechSynthesizer? _synthesizer;
        private MediaPlayer? _mediaPlayer;
        private bool _isPlaying;

        public event EventHandler<bool>? PlayStateChanged;

        public bool IsPlaying => _isPlaying;

        public TextToSpeechService(ILogger<TextToSpeechService> logger)
        {
            _logger = logger;
            try
            {
                _synthesizer = new SpeechSynthesizer();
                _mediaPlayer = new MediaPlayer();
                _mediaPlayer.MediaEnded += (s, e) =>
                {
                    _isPlaying = false;
                    PlayStateChanged?.Invoke(this, false);
                };
                _mediaPlayer.MediaFailed += (s, e) =>
                {
                    _isPlaying = false;
                    PlayStateChanged?.Invoke(this, false);
                };
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to initialize Windows SpeechSynthesizer or MediaPlayer.");
            }
        }

        public async Task SpeakTextAsync(string rawText)
        {
            if (string.IsNullOrWhiteSpace(rawText)) return;

            Stop();

            // Clean Markdown syntax, LaTeX, citations, and special chars for smooth natural reading
            var cleanText = CleanTextForSpeech(rawText);
            if (string.IsNullOrWhiteSpace(cleanText)) return;

            try
            {
                if (_synthesizer == null)
                {
                    _synthesizer = new SpeechSynthesizer();
                }

                if (_mediaPlayer == null)
                {
                    _mediaPlayer = new MediaPlayer();
                }

                var stream = await _synthesizer.SynthesizeTextToStreamAsync(cleanText);
                var mediaSource = MediaSource.CreateFromStream(stream, stream.ContentType);
                _mediaPlayer.Source = mediaSource;
                _mediaPlayer.Play();
                _isPlaying = true;
                PlayStateChanged?.Invoke(this, true);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed during text-to-speech synthesis.");
                _isPlaying = false;
                PlayStateChanged?.Invoke(this, false);
            }
        }

        public void Stop()
        {
            try
            {
                if (_mediaPlayer != null)
                {
                    _mediaPlayer.Pause();
                    _mediaPlayer.Source = null;
                }
                _isPlaying = false;
                PlayStateChanged?.Invoke(this, false);
            }
            catch { }
        }

        public void Pause()
        {
            try
            {
                if (_mediaPlayer != null && _isPlaying)
                {
                    _mediaPlayer.Pause();
                    _isPlaying = false;
                    PlayStateChanged?.Invoke(this, false);
                }
            }
            catch { }
        }

        public void Resume()
        {
            try
            {
                if (_mediaPlayer != null && !_isPlaying && _mediaPlayer.Source != null)
                {
                    _mediaPlayer.Play();
                    _isPlaying = true;
                    PlayStateChanged?.Invoke(this, true);
                }
            }
            catch { }
        }

        private static string CleanTextForSpeech(string markdown)
        {
            var text = markdown;
            // Remove code blocks
            text = Regex.Replace(text, @"```[\s\S]*?```", " Code snippet omitted. ");
            // Remove inline code
            text = Regex.Replace(text, @"`([^`]+)`", "$1");
            // Remove markdown headers
            text = Regex.Replace(text, @"^#{1,6}\s*", "", RegexOptions.Multiline);
            // Remove bold/italics
            text = Regex.Replace(text, @"(\*\*|__|\*|_)", "");
            // Remove links [text](url) -> text
            text = Regex.Replace(text, @"\[([^\]]+)\]\([^\)]+\)", "$1");
            // Remove image links
            text = Regex.Replace(text, @"!\[[^\]]*\]\([^\)]+\)", "");
            // Remove citations [1], (Smith et al., 2020)
            text = Regex.Replace(text, @"\[\d+\]", "");
            // Remove LaTeX $$...$$ or $...$
            text = Regex.Replace(text, @"\$\$[\s\S]*?\$\$", " Mathematical formula. ");
            text = Regex.Replace(text, @"\$[^\$]+\$", " Formula. ");
            // Clean extra whitespace
            text = Regex.Replace(text, @"\s+", " ").Trim();
            return text;
        }

        public void Dispose()
        {
            try
            {
                Stop();
                _mediaPlayer?.Dispose();
                _synthesizer?.Dispose();
            }
            catch { }
        }
    }
}
