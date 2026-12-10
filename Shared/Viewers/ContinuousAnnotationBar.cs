using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shell;

namespace RemoteFiles.Desktop;

/// <summary>连续模式嵌入共用标题栏的操作和底部状态栏的提示，不新增布局行或执行 I/O。</summary>
internal sealed class ContinuousAnnotationBar
{
    private readonly TextBlock titleBatch = new() { FontSize = 11, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock progress = new() { FontSize = 11, VerticalAlignment = VerticalAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(10, 0, 0, 0) };
    private readonly Button skip, retry;
    private readonly Geometry completedGeometry, remainingGeometry;
    public FrameworkElement StatusView { get; }
    public FrameworkElement ActionsView { get; }
    public event Action? SkipRequested;
    public event Action? RetryRequested;
    public event Action? EndRequested;
    public ContinuousAnnotationBar(FrameworkElement owner)
    {
        titleBatch.SetResourceReference(TextBlock.ForegroundProperty, "AnnotationActionBrush");
        progress.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        completedGeometry = (Geometry)owner.FindResource("IconAnnotationDoneGeometry");
        remainingGeometry = (Geometry)owner.FindResource("IconAnnotationPendingGeometry");
        titleBatch.Margin = new Thickness(0, 0, 6, 0);
        System.Windows.Automation.AutomationProperties.SetName(titleBatch, "顶部当前批次");
        skip = IconButton(owner, "IconSkipBatchGeometry", "跳过本批");
        retry = IconButton(owner, "IconRetryAnnotationGeometry", "重试");
        retry.Visibility = Visibility.Collapsed;
        var end = IconButton(owner, "IconEndAnnotationGeometry", "结束连续标注");
        ActionsView = new Border { Height = 26, Padding = new Thickness(6, 0, 2, 0),
            Margin = new Thickness(0, 2, 6, 0), BorderThickness = new Thickness(1),
            CornerRadius = (CornerRadius)owner.FindResource("ControlCornerRadius"), VerticalAlignment = VerticalAlignment.Center,
            Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { titleBatch, retry, skip, end } } };
        ActionsView.SetResourceReference(Border.BorderBrushProperty, "AnnotationActionBrush");
        skip.Click += (_, _) => SkipRequested?.Invoke();
        retry.Click += (_, _) => RetryRequested?.Invoke();
        end.Click += (_, _) => EndRequested?.Invoke();
        StatusView = progress;
        System.Windows.Automation.AutomationProperties.SetName(progress, "底部标注进度");
        System.Windows.Automation.AutomationProperties.SetName(ActionsView, "连续标注操作");
    }
    private static Button IconButton(FrameworkElement owner, string geometry, string caption)
    {
        var button = new Button { Style = owner.TryFindResource("IconButton") as Style,
            Width = 24, Height = 24, MinHeight = 24, ToolTip = caption, Margin = new Thickness(2, 0, 0, 0),
            Content = new System.Windows.Shapes.Path { Data = (Geometry)owner.FindResource(geometry),
                Style = owner.TryFindResource("IconGlyph") as Style, Width = 12, Height = 12, Stretch = Stretch.Uniform } };
        WindowChrome.SetIsHitTestVisibleInChrome(button, true);
        button.SetResourceReference(Control.ForegroundProperty, "AnnotationActionBrush");
        System.Windows.Automation.AutomationProperties.SetName(button, caption);
        return button;
    }
    public void Render(DayAnnotationSession session, bool transitioning, bool writing, bool imageFailed)
    {
        if (session.CurrentBatch is { } current) titleBatch.Text = current.Name;
        titleBatch.Visibility = session.IsStopped || session.IsFinished || session.IsLoading || transitioning
            ? Visibility.Hidden : Visibility.Visible;
        string saved = session.LastSavedBatch.Length > 0 ? $" · 批次 {session.LastSavedBatch} 已保存" : "";
        progress.Inlines.Clear();
        AddProgressIcon(completedGeometry, "已标注", "SuccessBrush");
        AddProgress($" {session.Completed}/{session.Total}", "SuccessBrush");
        AddProgress("   ", "MutedBrush");
        string remainingBrush = session.Remaining > 0 ? "AnnotationActionBrush" : "SuccessBrush";
        AddProgressIcon(remainingGeometry, "剩余未标注批次", remainingBrush);
        AddProgress($" {session.Remaining}", remainingBrush);
        AddProgress(saved, session.Error.Length > 0 || imageFailed ? "DangerBrush" : "SuccessBrush");
        var date = session.CurrentData?.Context.BatchDate ?? session.Date;
        string batchDescription = session.CurrentBatch is { } batch ? $" · {date:yyyy.MM.dd} · 批次 {batch.Name}" : "";
        string description = $"{session.Equipment}{batchDescription} · 已标注 {session.Completed}/{session.Total} · 剩余 {session.Remaining} 批" + saved;
        StatusView.ToolTip = description;
        System.Windows.Automation.AutomationProperties.SetHelpText(StatusView, description);
        ActionsView.ToolTip = StatusView.ToolTip;
        retry.Visibility = session.Error.Length > 0 || imageFailed ? Visibility.Visible : Visibility.Collapsed;
        retry.IsEnabled = !session.IsLoading && !transitioning && !writing && !session.IsStopped;
        skip.Visibility = session.IsFinished || session.IsStopped ? Visibility.Collapsed : Visibility.Visible;
        skip.IsEnabled = !session.IsLoading && !transitioning && !writing && session.CurrentBatch is not null;
        skip.ToolTip = session.CurrentPending ? "跳过本批" : "下一批";
    }
    private void AddProgress(string text, string brush)
    {
        var run = new Run(text);
        run.SetResourceReference(TextElement.ForegroundProperty, brush);
        progress.Inlines.Add(run);
    }
    private void AddProgressIcon(Geometry geometry, string caption, string brush)
    {
        var icon = new System.Windows.Shapes.Path { Data = geometry, Width = 12, Height = 12,
            Stretch = Stretch.Uniform, StrokeThickness = 1.3, StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, ToolTip = caption };
        icon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, brush);
        System.Windows.Automation.AutomationProperties.SetName(icon, caption);
        progress.Inlines.Add(new InlineUIContainer(icon) { BaselineAlignment = BaselineAlignment.Center });
    }
    public void Pulse() => StatusView.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.55, 1, TimeSpan.FromMilliseconds(450)));
}
