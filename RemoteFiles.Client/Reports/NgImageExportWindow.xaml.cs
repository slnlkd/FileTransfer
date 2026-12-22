using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using Serilog;

namespace RemoteFiles.Client;

public partial class NgImageExportWindow : Window
{
    private sealed record ModelSummary(string Label, int Count, int Total)
    {
        public double Share => Total > 0 ? (double)Count / Total : 0;
        public string Description => $"{Label} · {Count:N0} 批 · {Share:P1}";
    }

    private readonly NgImageExportViewModel model;
    private readonly CancellationToken connectionToken;
    private CancellationTokenSource? operation;
    private CancellationTokenSource? queryRequest;
    private readonly DispatcherTimer queryTimer = new();
    private long queryVersion;
    private bool resultsCurrent;
    private bool resettingFilters;
    private string? exportedDirectory;
    private bool initialized;
    private bool closed;

    internal NgImageExportWindow(NgImageExportViewModel model, CancellationToken connectionToken)
    {
        this.model = model;
        this.connectionToken = connectionToken;
        InitializeComponent();
        RemoteFiles.Desktop.ThemeLoader.ApplyClientPalette(this);
        queryTimer.Tick += QueryTimer_Tick;
        StartDate.SelectedDate = EndDate.SelectedDate = DateTime.Today.AddDays(-1);
        initialized = true;
        Loaded += FirstLoad;
        Closed += (_, _) =>
        {
            closed = true;
            queryTimer.Stop();
            queryRequest?.Cancel();
            operation?.Cancel();
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        SyncRenderBackground();
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == BackgroundProperty) SyncRenderBackground();
    }

    private void SyncRenderBackground()
    {
        // Match the native clear color before the first frame and when the theme changes.
        // The native render target defaults to black, independently of Window.Background.
        if (Background is SolidColorBrush brush
            && PresentationSource.FromVisual(this) is HwndSource { CompositionTarget: { } target })
            target.BackgroundColor = brush.Color;
    }

    private async void FirstLoad(object sender, RoutedEventArgs e)
    {
        Loaded -= FirstLoad;
        await QueryAsync();
    }

    private void FilterChanged(object sender, RoutedEventArgs e)
    {
        if (!initialized || closed || resettingFilters || operation is not null) return;
        if (string.IsNullOrWhiteSpace(RecipeNo.Text)) ExcludeRecipeButton.IsChecked = false;
        queryVersion++;
        resultsCurrent = false;
        queryRequest?.Cancel();
        queryTimer.Stop();
        ResetProgress();
        ClearIssues();
        OperationStatus.Text = "更新中…";
        queryTimer.Interval = TimeSpan.FromMilliseconds(sender is TextBox ? 500 : 1);
        queryTimer.Start();
        UpdateButtons();
    }

    private async void QueryTimer_Tick(object? sender, EventArgs e)
    {
        queryTimer.Stop();
        await QueryAsync();
    }

    private async void Filter_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        await QueryAsync();
    }

    private async void Reset_Click(object sender, RoutedEventArgs e)
    {
        if (closed || operation is not null) return;
        resettingFilters = true;
        try
        {
            StartDate.SelectedDate = EndDate.SelectedDate = DateTime.Today.AddDays(-1);
            EquipmentType.SelectedIndex = 0;
            EquipmentNo.Clear();
            RecipeNo.Clear();
            ExcludeRecipeButton.IsChecked = false;
        }
        finally { resettingFilters = false; }
        await QueryAsync();
    }

    private void ClearFilter_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: TextBox input }) return;
        input.Focus();
        input.Clear();
    }

    private async void Query_Click(object sender, RoutedEventArgs e) => await QueryAsync();

    private async Task QueryAsync()
    {
        if (closed || operation is not null) return;
        queryTimer.Stop();
        if (connectionToken.IsCancellationRequested)
        {
            resultsCurrent = false;
            ResetProgress();
            OperationStatus.Text = "连接已断开，请重新连接";
            UpdateButtons();
            return;
        }
        long version = ++queryVersion;
        resultsCurrent = false;
        queryRequest?.Cancel();
        ResetProgress();
        ClearIssues();
        if (StartDate.SelectedDate is not { } start || EndDate.SelectedDate is not { } end || end < start)
        {
            OperationStatus.Text = "请选择有效的日期范围";
            UpdateButtons();
            return;
        }
        string type = EquipmentType.SelectedIndex <= 0 ? "" : (string)((ComboBoxItem)EquipmentType.SelectedItem).Content;
        using var request = CancellationTokenSource.CreateLinkedTokenSource(connectionToken);
        queryRequest = request;
        var token = request.Token;
        OperationStatus.Text = StatisticsPanel.Visibility == Visibility.Visible ? "更新中…" : "正在查询…";
        StartProgress();
        UpdateButtons();
        bool IsCurrent() => !closed && version == queryVersion && ReferenceEquals(queryRequest, request);
        try
        {
            var progress = new Progress<int>(count =>
            {
                if (IsCurrent() && !token.IsCancellationRequested) OperationStatus.Text = $"正在查询 · {count:N0}";
            });
            await model.QueryAsync(new(start, end, type, EquipmentNo.Text, RecipeNo.Text), progress, token,
                ExcludeRecipeButton.IsChecked == true);
            token.ThrowIfCancellationRequested();
            if (!IsCurrent()) return;
            ShowStatistics();
            resultsCurrent = true;
            OperationStatus.Text = "";
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            if (IsCurrent()) OperationStatus.Text = "查询已取消，统计未更新";
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "NG 图片查询失败");
            if (IsCurrent()) OperationStatus.Text = $"查询失败，统计未更新 · {ex.Message}";
        }
        finally
        {
            if (ReferenceEquals(queryRequest, request)) queryRequest = null;
            if (!closed && version == queryVersion)
            {
                ExportProgress.Visibility = Visibility.Hidden;
                ExportProgress.IsIndeterminate = false;
            }
            if (!closed) UpdateButtons();
        }
    }

    private void ShowStatistics()
    {
        BatchTotal.Text = $"{model.BatchCount:N0}";
        AutomationProperties.SetName(BatchTotal, $"NG 批次总数 {BatchTotal.Text}");
        string summary = $"NG 批次总数 {BatchTotal.Text}";
        if (model.RecipeCount is { } recipes) summary += $" · Recipe {recipes:N0}";
        BatchTotal.ToolTip = summary;
        AutomationProperties.SetHelpText(BatchTotal, summary);
        ModelCounts.ItemsSource = new[] { "616", "9100", "AR3000", "AR7000" }
            .Select(label => new ModelSummary(label,
                model.ModelCounts.FirstOrDefault(count => string.Equals(count.Label, label, StringComparison.OrdinalIgnoreCase))?.Count ?? 0,
                model.BatchCount)).ToArray();

        StatisticsPanel.Visibility = Visibility.Visible;
    }

    private void ChooseDirectory_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "选择 NG 图片导出目录", InitialDirectory = DestinationBox.Text };
        if (dialog.ShowDialog(this) != true) return;
        DestinationBox.Text = dialog.FolderName;
        if (resultsCurrent) OperationStatus.Text = "";
        UpdateButtons();
    }

    private async void Export_Click(object sender, RoutedEventArgs e)
    {
        if (!ExportButton.IsEnabled) return;
        await RunAsync(async token =>
        {
            ClearIssues();
            StartProgress();
            OperationStatus.Text = "正在查找图片…";
            string directory = Path.GetFullPath(DestinationBox.Text);
            var result = await model.ExportAsync(directory, Report<NgExportProgress>(value =>
            {
                OperationStatus.Text = value.Stage;
                OperationStatus.Tag = value.Detail;
                ExportProgress.IsIndeterminate = value.Total is null;
                if (value.Total is > 0) ShowProgressCount(value.Completed, value.Total.Value);
            }), token);
            if (closed) return;
            ResetProgress();
            IssueGrid.ItemsSource = result.Issues;
            IssuePanel.Header = string.Join(" · ", result.Issues.GroupBy(issue => issue.Kind)
                .Select(group => $"{group.Key} {group.Count()}"));
            IssuePanel.Visibility = result.Issues.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            string state = result switch
            {
                { Cancelled: true } => "已取消",
                { Issues.Length: > 0 } => "导出结束，有未完成项",
                { Saved: 0, Skipped: 0 } => "没有可导出的图片",
                _ => "导出完成"
            };
            string summary = $"{state} · 已保存 {result.Saved:N0} 张";
            if (result.Skipped > 0) summary += $" · 相同图片已跳过 {result.Skipped:N0} 张";
            OperationStatus.Text = result.Failed > 0 ? $"{summary} · 下载失败 {result.Failed:N0} 张" : summary;
            if (result.Saved > 0 || result.Skipped > 0)
            {
                exportedDirectory = directory;
                OpenDirectoryLink.ToolTip = directory;
                OpenDirectoryLink.Visibility = Visibility.Visible;
            }
        });
    }

    private void OpenDirectory_Click(object sender, RoutedEventArgs e)
    {
        if (exportedDirectory is not { } directory) return;

        try
        {
            if (!Directory.Exists(directory))
                throw new DirectoryNotFoundException("导出目录不存在或当前无法访问。");
            using var process = Process.Start(new ProcessStartInfo(directory) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException)
        {
            Log.Warning(ex, "无法打开 NG 图片导出目录");
            OperationStatus.Text = $"无法打开导出目录 · {ex.Message}";
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        CancelButton.IsEnabled = false;
        queryTimer.Stop();
        queryRequest?.Cancel();
        operation?.Cancel();
        if (operation is null)
        {
            queryVersion++;
            ResetProgress();
            OperationStatus.Text = "查询已取消，统计未更新";
            UpdateButtons();
        }
    }

    private async Task RunAsync(Func<CancellationToken, Task> action)
    {
        if (closed || operation is not null || connectionToken.IsCancellationRequested) return;
        using var current = CancellationTokenSource.CreateLinkedTokenSource(connectionToken);
        operation = current;
        UpdateButtons();
        try { await action(current.Token); }
        catch (OperationCanceledException) when (current.IsCancellationRequested)
        {
            if (!closed)
            {
                ResetProgress();
                OperationStatus.Text = "已取消";
            }
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "NG 图片操作失败");
            if (!closed)
            {
                ResetProgress();
                OperationStatus.Text = ex.Message;
            }
        }
        finally
        {
            operation = null;
            if (!closed)
            {
                ExportProgress.IsIndeterminate = false;
                UpdateButtons();
            }
        }
    }

    private IProgress<T> Report<T>(Action<T> apply)
    {
        var current = operation;
        return new Progress<T>(value =>
        {
            if (!closed && current == operation && current is { IsCancellationRequested: false }) apply(value);
        });
    }

    private void ClearIssues()
    {
        IssueGrid.ItemsSource = null;
        IssuePanel.IsExpanded = false;
        IssuePanel.Visibility = Visibility.Collapsed;
    }

    private void StartProgress()
    {
        ResetProgress();
        ExportProgress.Value = 0;
        ExportProgress.IsIndeterminate = true;
        ExportProgress.Visibility = Visibility.Visible;
    }

    private void ResetProgress()
    {
        ExportProgress.Visibility = Visibility.Hidden;
        OperationStatus.Tag = "";
        ProgressCount.Text = ProgressPercent.Text = "";
        exportedDirectory = null;
        OpenDirectoryLink.ToolTip = null;
        OpenDirectoryLink.Visibility = Visibility.Collapsed;
    }

    private void ShowProgressCount(int completed, int total)
    {
        ExportProgress.Value = 100d * completed / total;
        ProgressCount.Text = $"{completed:N0} / {total:N0} 张";
        ProgressPercent.Text = $"{ExportProgress.Value:F0}%";
    }

    private void UpdateButtons()
    {
        bool idle = operation is null;
        bool querying = queryRequest is not null || queryTimer.IsEnabled;
        bool hasDirectory = DestinationBox.Text.Length > 0;
        bool hasBatches = model.BatchCount > 0;
        Filters.IsEnabled = idle;
        ExcludeRecipeButton.IsEnabled = idle && !string.IsNullOrWhiteSpace(RecipeNo.Text);
        ChooseDirectoryButton.IsEnabled = idle && !querying;
        ExportButton.IsEnabled = idle && !querying && resultsCurrent && !connectionToken.IsCancellationRequested && hasDirectory && hasBatches;
        string exportHint = (idle, hasDirectory, hasBatches) switch
        {
            (false, _, _) => "操作进行中",
            _ when querying => "正在更新查询结果",
            _ when !resultsCurrent => "当前筛选尚无有效查询结果",
            (_, false, _) => "请选择导出目录",
            (_, _, false) => "请先查询到可导出的 NG 批次",
            _ => "导出图片"
        };
        ExportButton.ToolTip = exportHint;
        AutomationProperties.SetHelpText(ExportButton, exportHint);
        CancelButton.IsEnabled = !idle || querying;
        CancelButton.Visibility = idle && !querying ? Visibility.Collapsed : Visibility.Visible;
    }
}
