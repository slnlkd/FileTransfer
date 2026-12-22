extern alias RemoteClient;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Transfer.Core.Remote;
using Browser = RemoteClient::RemoteFiles.Desktop.RemoteBrowser;
using NgModel = RemoteClient::RemoteFiles.Desktop.NgProgressViewModel;

internal static class NgOverviewViewChecks
{
    public static async Task RunAsync()
    {
        Type type = typeof(Browser).Assembly.GetType("RemoteFiles.Desktop.NgOverviewView")
            ?? throw new Exception("NG 面板尚不能脱离浏览器独立创建和验证交互");
        var view = (UserControl)Activator.CreateInstance(type)!;
        object? Call(string name, params object[] args) => type.GetMethod(name)!.Invoke(view, args);
        var model = (NgModel)type.GetProperty("Model")!.GetValue(view)!;
        T Part<T>(string name) where T : class => view.FindName(name) as T ?? throw new Exception("缺少面板控件 " + name);
        void Subscribe(string name, Action<EventArgs> action)
        {
            EventHandler handler = (_, args) => action(args);
            var info = type.GetEvent(name)!;
            info.AddEventHandler(view, Delegate.CreateDelegate(info.EventHandlerType!, handler.Target, handler.Method));
        }
        var panel = new Grid(); panel.Children.Add(view);
        var host = new Window { Content = panel, Width = 900, Height = 620, Left = -32000, Top = -32000, ShowInTaskbar = false, ShowActivated = false };
        try
        {
            host.Show();
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            model.SetPath("A601");
            Call("EnsureDefaultDates", new DateTime(2026, 11, 20));
            var start = Part<DatePicker>("NgStartDate"); var end = Part<DatePicker>("NgEndDate");
            string StartText() => (string)type.GetProperty("StartText")!.GetValue(view)!;
            string EndText() => (string)type.GetProperty("EndText")!.GetValue(view)!;
            Check(start.SelectedDate == new DateTime(2026, 11, 13) && end.SelectedDate == new DateTime(2026, 11, 19), "组件默认查询截至昨天的近七天");
            Part<Button>("RangeButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            host.UpdateLayout();
            start.ApplyTemplate();
            var calendarButton = (Button)start.Template.FindName("PART_Button", start);
            var editor = (DatePickerTextBox)start.Template.FindName("PART_TextBox", start);
            DependencyObject? dateHit = start.InputHitTest(new Point(12, start.ActualHeight / 2)) as DependencyObject;
            while (dateHit is not null && !ReferenceEquals(dateHit, calendarButton)) dateHit = VisualTreeHelper.GetParent(dateHit);
            Check(ReferenceEquals(dateHit, calendarButton), "日期文字区域点击应命中日历按钮，而不是文本编辑框");
            calendarButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(start.IsDropDownOpen && !editor.IsVisible, "日期区域应与导出一致：打开日历且不进入文字编辑");
            start.IsDropDownOpen = false;
            int queries = 0, returns = 0, copies = 0;
            string? opened = null;
            Subscribe("QueryRequested", _ => queries++);
            Subscribe("ReturnRequested", _ => returns++);
            Subscribe("BatchOpenRequested", args => opened = ((RemoteNgBatch)args.GetType().GetProperty("Batch")!.GetValue(args)!).Path);
            Subscribe("BatchCopyRequested", _ => copies++);
            end.SelectedDate = new(2026, 11, 18);
            await Task.Delay(40);
            Check(queries == 0, "编辑中的日期不得触发查询");
            start.SelectedDate = new(2026, 11, 14);
            end.SelectedDate = new(2026, 11, 19);
            await Task.Delay(40);
            Part<Button>("ApplyRange").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(queries == 1 && StartText() == "2026-11-14", "应用后只查询最终范围一次");
            Part<Button>("RangeButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            queries = 0;
            Part<Button>("NgTodayButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(queries == 1 && start.SelectedDate == DateTime.Today && end.SelectedDate == start.SelectedDate, "今天快捷日期应只查询当天并只发出一次查询请求");
            await Task.Delay(40);
            Check(queries == 1, "快捷范围不能遗留第二次自动查询");
            Part<Button>("RangeButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            host.UpdateLayout();
            calendarButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var calendar = (Calendar)((Popup)start.Template.FindName("PART_Popup", start)).Child;
            calendar.SelectedDate = new(2026, 11, 19);
            await Task.Delay(40);
            Check(queries == 1 && StartText() != "2026-11-19", "日期草稿不能影响当前查询");
            start.IsDropDownOpen = false;
            Part<Button>("RangeButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(start.SelectedDate == DateTime.Today, "取消恢复上次范围");
            Part<Button>("NgOverviewReturnButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(returns == 1, "返回只通知宿主而不自行切换浏览器");
            start.SelectedDate = new(2026, 11, 19); end.SelectedDate = new(2026, 11, 20);
            RemoteNgDay[] days = [new(new(2026, 11, 20), [new("181_3", "A601/20261120/181_3", false), new("182_3", "A601/20261120/182_3", true)])];
            await model.QueryAsync(StartText(), EndText(), (_, _, _, _) => Task.FromResult(days),
                statisticsQuery: (_, _, _) => Task.FromResult(new RemoteAnnotationStatistics[] { new("616", 3, 1), new("9100", 1, 0) }));
            Call("Render", true);
            host.UpdateLayout();
            Check(model.Total == 2 && model.Pending == 1, "日期进度应保留完整结果");
            int dayStarts = 0;
            Subscribe("DayAnnotationRequested", _ => dayStarts++);
            var progressButton = Descendants<Button>(view).Single(item =>
                System.Windows.Automation.AutomationProperties.GetName(item) == "连续标注 2026.11.20");
            Check(progressButton.Content is StackPanel && progressButton.IsEnabled, "日期进度本身应为连续标注入口");
            var progressMark = ((StackPanel)progressButton.Content).Children.OfType<Control>().Single();
            progressMark.ApplyTemplate();
            var dayIcons = Descendants<System.Windows.Shapes.Path>(progressMark).ToArray();
            var pageIcons = Descendants<System.Windows.Shapes.Path>(Part<Button>("NgPageAnnotationButton")).ToArray();
            Check(dayIcons.Single(icon => icon.Stroke != null).Data.ToString() != pageIcons.Single(icon => icon.Stroke != null).Data.ToString()
                && dayIcons.Any(icon => icon.Fill == view.FindResource("AccentBrush"))
                && pageIcons.Any(icon => icon.Fill == view.FindResource("AccentBrush")),
                "当天日历与全时段队列应有不同轮廓和统一的启动标识");
            var dayExpander = Descendants<Expander>(view).Single();
            bool wasExpanded = dayExpander.IsExpanded;
            var click = new RoutedEventArgs(Button.ClickEvent);
            progressButton.RaiseEvent(click);
            Check(dayStarts == 1 && click.Handled && dayExpander.IsExpanded == wasExpanded, "点击进度只请求连续标注，不改变日期展开状态");
            model.SetBatchAnnotated("A601/20261120/181_3", true);
            Call("Render", true); host.UpdateLayout();
            Check(!progressButton.IsEnabled && progressButton.IsVisible && progressButton.Opacity == 1, "全部完成保留进度颜色但不允许启动");
            progressMark.ApplyTemplate();
            Check(Descendants<System.Windows.Shapes.Path>(progressMark).Single().Stroke == view.FindResource("SuccessBrush"),
                "已完成日期仍显示绿色完成图标");
            progressButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(dayStarts == 1, "已完成进度不得发出连续标注请求");
            model.SetBatchAnnotated("A601/20261120/181_3", false);
            Call("Render", true); host.UpdateLayout();
            Check(progressButton.IsEnabled, "撤销完成状态后恢复连续标注入口");
            Check(model.Rows[0].VisibleBatches.Count == 2 && view.FindName("NgAllFilter") == null, "两类批次应同时可见");
            var stats = Part<Button>("StatisticsButton");
            var flyout = Part<Border>("NgStatisticsPanel");
            stats.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            host.UpdateLayout();
            Check(flyout.IsVisible && flyout.TranslatePoint(new Point(flyout.ActualWidth, 0), view).X <= view.ActualWidth
                && Part<TextBlock>("TotalRate").Text == "80%" && Part<ItemsControl>("NgEquipmentStatistics").Items.Count == 2,
                "统计面板须留在窗口内，按机型加权合计且无重复合计行");
            stats.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(!flyout.IsVisible, "再次点击统计应关闭浮层");
            var button = Descendants<Button>(view).Single(item => item.DataContext is RemoteNgBatch { Name: "181_3" });
            var batchMark = ((Grid)button.Content).Children.OfType<Control>().Single();
            batchMark.ApplyTemplate();
            Check(Descendants<System.Windows.Shapes.Path>(batchMark).Single().Stroke == view.FindResource("AnnotationActionBrush"),
                "未标注批次应显示琥珀色时钟");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(opened == "A601/20261120/181_3", "打开请求须保留完整批次路径");
            type.GetProperty("CanCopyBatch")!.SetValue(view, true);
            type.GetProperty("SessionVersion")!.SetValue(view, 1);
            OpenContext(button);
            var copy = button.ContextMenu!.Items.OfType<MenuItem>().Single();
            copy.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Check(copies == 1, "复制请求交由宿主处理");
            type.GetProperty("SessionVersion")!.SetValue(view, 2);
            copy.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Check(copies == 1, "连接变化后旧菜单不得继续请求复制");
            start.SelectedDate = null;
            Check(!model.HasResult && Part<ItemsControl>("NgOverviewDays").Items.Count == 0, "日期更改应清空旧结果");
            await model.QueryAsync(StartText(), EndText(), (_, _, _, _) => throw new Exception("无效日期不应访问网络"));
            Call("Render", true);
            Check(Part<TextBlock>("NgOverviewMessage").Text.Contains("有效日期"), "无结果时保留日期错误提示");
            start.SelectedDate = new(2026, 11, 19);
            int queriesBeforeUnload = queries;
            var pending = new TaskCompletionSource<RemoteNgDay[]>(TaskCreationOptions.RunContinuationsAsynchronously);
            CancellationToken queryToken = default;
            var query = model.QueryAsync(StartText(), EndText(), (_, _, _, ct) => { queryToken = ct; return pending.Task; });
            host.Content = null;
            await System.Windows.Threading.Dispatcher.Yield();
            Check(queryToken.IsCancellationRequested, "组件卸载应取消未完成查询");
            await Task.Delay(40);
            Check(queries == queriesBeforeUnload, "组件卸载应取消尚未执行的日期自动查询");
            pending.SetResult(days);
            Check(!await query && !model.HasResult, "组件卸载后拒绝迟到查询结果");
            Console.WriteLine("通过：独立 NG 组件日期草稿、统计浮层、批次事件、旧菜单隔离及卸载取消");
        }
        finally { host.Close(); model.Dispose(); }
    }

    private static void OpenContext(FrameworkElement target)
    {
        var args = (ContextMenuEventArgs)Activator.CreateInstance(typeof(ContextMenuEventArgs), BindingFlags.Instance | BindingFlags.NonPublic,
            null, [target, true, 0d, 0d], null)!;
        target.RaiseEvent(args);
    }
    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }
    private static void Check(bool value, string message) { if (!value) throw new Exception(message); }
}
