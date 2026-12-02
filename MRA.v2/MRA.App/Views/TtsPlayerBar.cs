using Microsoft.Maui.Controls.Shapes;
using MRA.App.Services;

namespace MRA.App.Views;

/// <summary>
/// Compact, non-intrusive audio playback bar shown whenever TTS is speaking or paused.
/// Provides Pause/Resume, Stop, Previous/Next sentence, and Natural Voice selection.
/// </summary>
public sealed class TtsPlayerBar : Border
{
    private readonly NaturalTtsService _tts;
    private readonly Func<Task> _onPickVoice;

    private readonly Button _playPauseBtn;
    private readonly Button _stopBtn;
    private readonly Button _prevBtn;
    private readonly Button _nextBtn;
    private readonly Button _voiceBtn;
    private readonly Label _statusLbl;

    public TtsPlayerBar(NaturalTtsService tts, Func<Task> onPickVoice)
    {
        _tts = tts;
        _onPickVoice = onPickVoice;

        IsVisible = false;
        StrokeShape = new RoundRectangle { CornerRadius = 10 };
        StrokeThickness = 1;
        Padding = new Thickness(10, 6);
        SetDynamicResource(BackgroundColorProperty, "SurfaceElevatedColor");
        SetDynamicResource(StrokeProperty, "AccentColor");

        _playPauseBtn = MakeBtn("⏸ Pause", true);
        _playPauseBtn.Clicked += (_, _) => _tts.TogglePauseResume();

        _stopBtn = MakeBtn("■ Stop", false);
        _stopBtn.SetDynamicResource(Button.TextColorProperty, "ErrorColor");
        _stopBtn.Clicked += (_, _) => _tts.Stop();

        _prevBtn = MakeBtn("⏮", false);
        SemanticProperties.SetDescription(_prevBtn, "Previous sentence");
        _prevBtn.Clicked += (_, _) => _tts.SkipPrevious();

        _nextBtn = MakeBtn("⏭", false);
        SemanticProperties.SetDescription(_nextBtn, "Next sentence");
        _nextBtn.Clicked += (_, _) => _tts.SkipNext();

        _voiceBtn = MakeBtn("Voice", false);
        SemanticProperties.SetDescription(_voiceBtn, "Choose text-to-speech voice");
        _voiceBtn.SetDynamicResource(Button.TextColorProperty, "AccentColor");
        _voiceBtn.Clicked += async (_, _) => await _onPickVoice();

        _statusLbl = new Label
        {
            FontSize = 11.5,
            VerticalOptions = LayoutOptions.Center,
            LineBreakMode = LineBreakMode.TailTruncation
        };
        _statusLbl.SetDynamicResource(Label.TextColorProperty, "TextSecondaryColor");

        var grid = new Grid
        {
            ColumnDefinitions =
            [
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto)
            ],
            ColumnSpacing = 6
        };
        grid.Add(_playPauseBtn, 0, 0);
        grid.Add(_stopBtn, 1, 0);
        grid.Add(_prevBtn, 2, 0);
        grid.Add(_nextBtn, 3, 0);
        grid.Add(_statusLbl, 4, 0);
        grid.Add(_voiceBtn, 5, 0);

        Content = grid;
        _tts.StateChanged += () => MainThread.BeginInvokeOnMainThread(Refresh);
        Refresh();
    }

    private static Button MakeBtn(string text, bool accent)
    {
        var btn = new Button
        {
            Text = text,
            FontSize = 11.5,
            Padding = new Thickness(8, 4),
            CornerRadius = 6
        };
        if (!accent)
        {
            btn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceColor");
            btn.SetDynamicResource(Button.TextColorProperty, "TextPrimaryColor");
        }
        return btn;
    }

    private void Refresh()
    {
        IsVisible = _tts.State != TtsPlaybackState.Stopped;
        if (!IsVisible) return;

        _playPauseBtn.Text = _tts.State == TtsPlaybackState.Playing ? "⏸ Pause" : "▶ Resume";
        var idx = Math.Min(_tts.CurrentSentenceIndex + 1, Math.Max(1, _tts.TotalSentences));
        _statusLbl.Text = $"{_tts.CurrentTitle} · {idx}/{_tts.TotalSentences} · {_tts.CurrentVoiceName}";
    }
}
