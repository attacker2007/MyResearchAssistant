using Microsoft.Maui.Controls.Shapes;
using MRA.App.Services;
using MRA.Core.Background;

namespace MRA.App.Views;

/// <summary>
/// Unobtrusive 1-line status pill that ONLY appears while background work is actively running
/// and auto-hides the instant all tasks complete.
/// </summary>
public sealed class BackgroundActivityBanner : Border
{
    private readonly IBackgroundActivityManager _bg;
    private readonly Label _statusLbl = new() { FontSize = 12, VerticalOptions = LayoutOptions.Center, LineBreakMode = LineBreakMode.TailTruncation };
    private readonly ActivityIndicator _spinner = new() { IsRunning = true, WidthRequest = 16, HeightRequest = 16, VerticalOptions = LayoutOptions.Center };
    private readonly Button _cancelBtn = new() { Text = "✕", FontSize = 11, Padding = new Thickness(8, 2), CornerRadius = 6 };
    private string? _activeId;
    private int _refreshScheduled;

    public BackgroundActivityBanner(IBackgroundActivityManager bg, LocalizationService loc)
    {
        _bg = bg;

        StrokeShape = new RoundRectangle { CornerRadius = 8 };
        StrokeThickness = 1;
        Padding = new Thickness(10, 5);
        IsVisible = false;
        this.SetDynamicResource(BackgroundColorProperty, "SurfaceElevatedColor");
        this.SetDynamicResource(StrokeProperty, "BorderColor");
        _statusLbl.SetDynamicResource(Label.TextColorProperty, "TextSecondaryColor");
        _cancelBtn.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceColor");
        _cancelBtn.SetDynamicResource(Button.TextColorProperty, "ErrorColor");

        _cancelBtn.Clicked += (_, _) =>
        {
            if (!string.IsNullOrEmpty(_activeId)) _bg.Cancel(_activeId);
        };

        var row = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            ColumnSpacing = 8
        };
        row.Add(_spinner, 0, 0);
        row.Add(_statusLbl, 1, 0);
        row.Add(_cancelBtn, 2, 0);
        Content = row;

        _bg.ActivitiesChanged += ScheduleRefresh;
        RefreshNow();
    }

    private void ScheduleRefresh()
    {
        if (Interlocked.Exchange(ref _refreshScheduled, 1) == 1) return;
        _ = Task.Run(async () =>
        {
            await Task.Delay(150);
            Interlocked.Exchange(ref _refreshScheduled, 0);
            MainThread.BeginInvokeOnMainThread(RefreshNow);
        });
    }

    private void RefreshNow()
    {
        var active = _bg.GetActivities().Where(a => a.IsActive).ToList();
        IsVisible = active.Count > 0;
        _spinner.IsRunning = IsVisible;
        if (!IsVisible)
        {
            _activeId = null;
            return;
        }

        var top = active[0];
        _activeId = top.Id;
        var extra = active.Count > 1 ? $" (+{active.Count - 1} more)" : "";
        _statusLbl.Text = $"{top.Title}: {top.StatusMessage}{extra}";
    }
}
