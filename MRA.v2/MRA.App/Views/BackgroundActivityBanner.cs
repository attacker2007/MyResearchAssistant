using Microsoft.Maui.Controls.Shapes;
using MRA.App.Services;
using MRA.Core.Background;

namespace MRA.App.Views;

/// <summary>
/// Throttled compact live banner showing concurrent background activities without causing UI redraw lag.
/// </summary>
public sealed class BackgroundActivityBanner : Border
{
    private readonly IBackgroundActivityManager _bg;
    private readonly LocalizationService _loc;
    private readonly VerticalStackLayout _list = new() { Spacing = 6 };
    private readonly Label _header = new() { FontAttributes = FontAttributes.Bold, FontSize = 13 };
    private readonly Button _clearBtn = new() { FontSize = 11, Padding = new Thickness(8, 4) };
    private int _refreshScheduled;

    public BackgroundActivityBanner(IBackgroundActivityManager bg, LocalizationService loc)
    {
        _bg = bg;
        _loc = loc;

        StrokeShape = new RoundRectangle { CornerRadius = 10 };
        StrokeThickness = 1;
        Padding = new Thickness(12, 8);
        IsVisible = false;
        this.SetDynamicResource(BackgroundColorProperty, "SurfaceElevatedColor");
        this.SetDynamicResource(StrokeProperty, "BorderColor");

        _clearBtn.Clicked += (_, _) => _bg.ClearFinished();

        var topRow = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            ColumnSpacing = 8
        };
        topRow.Add(_header, 0, 0);
        topRow.Add(_clearBtn, 1, 0);

        Content = new VerticalStackLayout
        {
            Spacing = 6,
            Children = { topRow, _list }
        };

        _bg.ActivitiesChanged += ScheduleRefresh;
        _loc.PropertyChanged += (_, _) => ScheduleRefresh();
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
        var items = _bg.GetActivities();
        IsVisible = items.Count > 0;
        if (!IsVisible) return;

        _header.Text = $"{_loc["Bg_Activities"]} ({_bg.ActiveCount} active)";
        _clearBtn.Text = _loc["Bg_Clear"];
        _list.Children.Clear();

        foreach (var act in items.Take(4))
        {
            var row = new Grid
            {
                ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
                ColumnSpacing = 8
            };

            var info = new VerticalStackLayout { Spacing = 2 };
            info.Children.Add(new Label
            {
                Text = $"{act.Title} — {act.StatusMessage}",
                FontSize = 12,
                LineBreakMode = LineBreakMode.TailTruncation
            });

            if (act.IsActive)
            {
                info.Children.Add(new ProgressBar
                {
                    Progress = act.Progress >= 0 ? act.Progress : 0.35,
                    HeightRequest = 4
                });
            }

            row.Add(info, 0, 0);

            if (act.IsActive)
            {
                var cancelBtn = new Button
                {
                    Text = _loc["Bg_Cancel"],
                    FontSize = 11,
                    Padding = new Thickness(8, 4)
                };
                cancelBtn.SetDynamicResource(Button.BackgroundColorProperty, "ErrorColor");
                cancelBtn.Clicked += (_, _) => _bg.Cancel(act.Id);
                row.Add(cancelBtn, 1, 0);
            }

            _list.Children.Add(row);
        }
    }
}
