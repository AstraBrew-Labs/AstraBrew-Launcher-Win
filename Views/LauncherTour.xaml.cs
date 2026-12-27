using System;
using System.Collections.Generic;
using System.Linq;
using AstraBrew_Launcher.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.System;

namespace AstraBrew_Launcher.Views;

public sealed partial class LauncherTour : UserControl
{
    private TourChapter[] _chapters = [];
    private readonly Dictionary<ScrollViewer, double> _offsets = new();
    private Page _original = null!;
    private string _origin = string.Empty;
    private Grid _stage = null!;
    private Action<string, bool> _showPage = null!;
    private Page? _page;
    private FrameworkElement? _target;
    private int _chapter = -1, _index;
    private bool _reveal;
    private (TourBounds Spot, double Width, double Height)? _layout;
    internal event EventHandler? Finished;

    public LauncherTour()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    internal void Prepare(string origin, Page original, Grid stage, Action<string, bool> showPage)
    {
        _origin = origin;
        _original = original;
        _stage = stage;
        _showPage = showPage;
        string launch = TavernInstances.IsTauri ? "Tauri" : TavernSettings.Mode switch
        {
            LaunchMode.Desktop => "Desktop",
            LaunchMode.Server => "Server",
            _ => "Browser"
        };
        _chapters = TourChapter.Create(TavernInstances.IsTauri, TavernInstances.Current.IsInstalled,
            LauncherSettings.DataLocation == DataLocationMode.Global, LauncherSettings.IsSimpleLevel, launch);
        Progress.Maximum = _chapters.Sum(c => c.Steps.Length);
        for (int i = 0; i < _chapters.Length; ++i)
        {
            int chapter = i;
            var item = new MenuFlyoutItem { Text = L.F("Setup.Tour.Chapter.Label", i + 1, L.Get(_chapters[i].LabelKey)) };
            item.Click += (_, _) => ShowStep(chapter, 0);
            ChapterMenu.Items.Add(item);
        }
    }

    internal static CharacterDetail SampleCard() => new()
    {
        Name = L.Get("Setup.Tour.Sample.Name"),
        Creator = L.Get("Setup.Tour.Sample.Label"),
        FileName = "example.json", Monogram = "A", ModifiedLabel = "—",
        Description = L.Get("Setup.Tour.Sample.Description"),
        FirstMessage = L.Get("Setup.Tour.Sample.Greeting")
    };

    // 按需构建一页，复用实际 XAML 和布局，不经过有副作用的正常导航或保留整个页面栈。
    private static Page Preview(string route) => route switch
    {
        "dashboard" => new DashboardPage { TourPreview = true },
        "versions" => new VersionPage { TourPreview = true },
        "tavern" => new TavernConfigPage { TourPreview = true },
        "resources" => new ResourcesPage(tourPreview: true),
        "workbench" => new WorkbenchPage(SampleCard()),
        "extensions" => new ExtensionsPage { TourPreview = true },
        "console" => new ConsolePage { TourPreview = true },
        "logs" => new LogsPage { TourPreview = true },
        "settings" => new SettingsPage { TourPreview = true },
        "about" => new AboutPage { TourPreview = true },
        _ => throw new ArgumentOutOfRangeException(nameof(route))
    };

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        LayoutUpdated += OnLayoutUpdated;
        // 首次和手动重看都从仪表盘开始，原页面仅用于复用和退出时恢复。
        ShowStep(0, 0);
    }

    internal void End()
    {
        Loaded -= OnLoaded;
        LayoutUpdated -= OnLayoutUpdated;
        ChapterMenu.Hide();
        _stage.Children.Clear();
        foreach (var (scroll, offset) in _offsets)
            if (scroll.IsLoaded) scroll.ChangeView(null, offset, null, disableAnimation: true);
        _offsets.Clear();
    }

    private void ShowStep(int chapter, int index)
    {
        var section = _chapters[chapter];
        var step = section.Steps[index];
        if (chapter != _chapter)
        {
            _target = null;
            _stage.Children.Clear();
            bool original = section.Route == _origin;
            _page = original ? _original : Preview(section.Route);
            _showPage(section.Route, original);
            if (!original) _stage.Children.Add(_page);
            _chapter = chapter;
            ChapterTitle.Text = L.F("Setup.Tour.Chapter.Label", chapter + 1, L.Get(section.LabelKey));
        }
        _index = index;
        int position = _chapters.Take(chapter).Sum(c => c.Steps.Length) + index + 1;
        bool last = position == Progress.Maximum;
        Progress.Value = position;
        Counter.Text = L.F("Setup.Tour.Progress.Label", position, (int)Progress.Maximum);
        StepTitle.Text = L.Get(step.TitleKey);
        string hint = L.Get(step.HintKey);
        StepHint.Text = position == 1 ? L.F("Setup.Tour.Intro.Hint", hint) : hint;
        AutomationProperties.SetName(Explanation, $"{ChapterTitle.Text}  {Counter.Text}  {StepTitle.Text}  {StepHint.Text}");
        BackButton.Visibility = position == 1 ? Visibility.Collapsed : Visibility.Visible;
        SkipButton.Visibility = last ? Visibility.Collapsed : Visibility.Visible;
        NextButton.Content = L.Get(last ? "Setup.Tour.Done.Label" : "Setup.Action.Next");
        NextButton.Focus(FocusState.Programmatic);
        TipScroll.ChangeView(null, 0, null, disableAnimation: true);
        _reveal = true;
        _target = null;
        _layout = null;
        PositionTip();
    }

    private void Surface_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        SurfaceBounds.Rect = new Rect(0, 0, e.NewSize.Width, e.NewSize.Height);
        bool compact = e.NewSize.Height < 560;
        TipBody.Padding = compact ? new Thickness(16, 10, 16, 10) : new Thickness(20, 17, 20, 16);
        TipBody.RowSpacing = compact ? 7 : 12;
        Tip.Width = Math.Min(compact ? 400 : 364, Math.Max(0, e.NewSize.Width - 24));
        Tip.MaxHeight = Math.Max(0, e.NewSize.Height - 24);
        _reveal = true;
        _layout = null;
    }

    private void OnLayoutUpdated(object? sender, object e) => PositionTip();

    private FrameworkElement? FindTarget(string name)
    {
        if (_page?.FindName(name) is not FrameworkElement { IsLoaded: true, ActualWidth: > 0, ActualHeight: > 0 } item)
            return null;
        for (DependencyObject? node = item; node != null && node != _page; node = VisualTreeHelper.GetParent(node))
            if (node is UIElement { Visibility: Visibility.Collapsed }) return null;
        return item;
    }

    private void PositionTip()
    {
        if (_page == null || _chapter < 0) return;
        var step = _chapters[_chapter].Steps[_index];
        var target = _target ?? FindTarget(step.Target);
        TourBounds spot = default;
        if (target != null && target.XamlRoot == XamlRoot)
        {
            if (_reveal || target != _target)
            {
                _reveal = false;
                _target = target;
                if (_page == _original)
                    for (DependencyObject? node = target; node != null && node != _page; node = VisualTreeHelper.GetParent(node))
                        if (node is ScrollViewer scroll) _offsets.TryAdd(scroll, scroll.VerticalOffset);
                target.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false, VerticalAlignmentRatio = 0.22 });
            }
            var rect = target.TransformToVisual(this).TransformBounds(new Rect(0, 0, target.ActualWidth, target.ActualHeight));
            spot = new TourBounds(rect.X, rect.Y, rect.Width, rect.Height).Spotlight(ActualWidth, ActualHeight);
        }
        // 仪表盘指标也会触发布局更新；尺寸没变时不写回，避免循环布局。
        var layout = (spot, Tip.ActualWidth, Tip.ActualHeight);
        if (_layout == layout) return;
        _layout = layout;
        Tip.MaxHeight = spot.CardHeightLimit(ActualWidth, ActualHeight, Tip.Width);
        SetCutout(spot);
        Canvas.SetLeft(FocusRing, spot.X);
        Canvas.SetTop(FocusRing, spot.Y);
        FocusRing.Width = spot.Width;
        FocusRing.Height = spot.Height;
        var (x, y) = spot.PlaceCard(ActualWidth, ActualHeight, Tip.ActualWidth, Tip.ActualHeight);
        Canvas.SetLeft(Tip, x);
        Canvas.SetTop(Tip, y);
    }

    // 用圆角路径开孔，避免浅色主题下焦点框四角漏出方形亮块。
    private void SetCutout(TourBounds spot)
    {
        Cutout.Figures.Clear();
        if (spot.Width == 0 || spot.Height == 0) return;
        double radius = Math.Min(FocusRing.CornerRadius.TopLeft, Math.Min(spot.Width, spot.Height) / 2);
        double left = spot.X, top = spot.Y, right = spot.Right, bottom = spot.Bottom;
        var outline = new PathFigure { StartPoint = new Point(left + radius, top), IsClosed = true };
        void Corner(Point from, Point control, Point to)
        {
            outline.Segments.Add(new LineSegment { Point = from });
            outline.Segments.Add(new QuadraticBezierSegment { Point1 = control, Point2 = to });
        }
        Corner(new(right - radius, top), new(right, top), new(right, top + radius));
        Corner(new(right, bottom - radius), new(right, bottom), new(right - radius, bottom));
        Corner(new(left + radius, bottom), new(left, bottom), new(left, bottom - radius));
        Corner(new(left, top + radius), new(left, top), new(left + radius, top));
        Cutout.Figures.Add(outline);
    }

    private void Tour_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Escape) return;
        e.Handled = true;
        Finish();
    }

    private void Finish() => Finished?.Invoke(this, EventArgs.Empty);
    private void Finish_Click(object sender, RoutedEventArgs e) => Finish();
    private void Back_Click(object sender, RoutedEventArgs e)
    {
        if (_index > 0) ShowStep(_chapter, _index - 1);
        else if (_chapter > 0) ShowStep(_chapter - 1, _chapters[_chapter - 1].Steps.Length - 1);
    }

    private void Next_Click(object sender, RoutedEventArgs e)
    {
        if (_index + 1 < _chapters[_chapter].Steps.Length) ShowStep(_chapter, _index + 1);
        else if (_chapter + 1 < _chapters.Length) ShowStep(_chapter + 1, 0);
        else Finish();
    }
}
