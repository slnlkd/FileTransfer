extern alias RemoteClient;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Transfer.Core;
using Transfer.Core.Remote;
using ClientWindow = RemoteClient::RemoteFiles.Client.MainWindow;

internal static class NgImageExportWindowChecks
{
    public static async Task RunAsync()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var peers = new List<TcpClient>();
        var assembly = typeof(ClientWindow).Assembly;
        var modelType = assembly.GetType("RemoteFiles.Client.NgImageExportViewModel", true)!;
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var model = Activator.CreateInstance(modelType, flags, null,
            [new RemoteFileClient("127.0.0.1", port), new[] { $"127.0.0.1:{port}" },
                new Func<string, int, RemoteFileClient>((host, peerPort) => new(host, peerPort))], null)!;
        var window = (Window)Activator.CreateInstance(assembly.GetType("RemoteFiles.Client.NgImageExportWindow", true)!,
            flags, null, [model, CancellationToken.None], null)!;
        window.Left = window.Top = -32000;
        window.ShowActivated = window.ShowInTaskbar = false;
        T Part<T>(string name) where T : FrameworkElement => (T)window.FindName(name);
        void Click(string name) => Part<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        async Task<(TcpClient Client, NgImageExportFilter Filter)> Receive()
        {
            var client = await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(4));
            peers.Add(client);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            var request = await Wire.ReadAsync<RemoteRequest>(client.GetStream(), timeout.Token);
            if (request.Command != "ng-image-export-query" || request.NgExportFilter is null)
                throw new Exception("自动查询必须调用现有只读查询命令");
            return (client, request.NgExportFilter);
        }
        async Task Finish((TcpClient Client, NgImageExportFilter Filter) request, int count)
        {
            var rows = Enumerable.Range(1, count).Select(index => new NgImageExportRow(request.Filter.StartDate,
                request.Filter.EquipmentType.Length == 0 ? "616" : request.Filter.EquipmentType,
                "EQ1", $"181_{index}", "R9", "127.0.0.1")).ToArray();
            await Wire.WriteAsync(request.Client.GetStream(), new RemoteResponse(true) { NgExportRows = rows }, default);
            await Wire.WriteAsync(request.Client.GetStream(), new RemoteResponse(true, Total: count, Stage: "完成"), default);
        }
        string Total() => Part<TextBlock>("BatchTotal").Text;
        bool CanExport() => Part<Button>("ExportButton").IsEnabled;
        try
        {
            window.Show();
            var initial = await Receive();
            await Finish(initial, 3);
            await Wait(() => Total() == "3" && !Part<Button>("CancelButton").IsVisible);
            window.UpdateLayout();
            foreach (var name in new[] { "StartDate", "EndDate", "EquipmentType", "EquipmentNo", "RecipeNo", "ResetButton" })
                if (Math.Abs(Part<Control>(name).ActualHeight - 32) > 0.75)
                    throw new Exception($"导出筛选控件高度不一致 {name} {Part<Control>(name).ActualHeight}");
            ServerTabsChecks.CaptureStandalone(window, "export.png");
            var excludeRecipe = window.FindName("ExcludeRecipeButton") as CheckBox
                ?? throw new Exception("RecipeNo 必须提供反向筛选图标开关");
            if (excludeRecipe.IsEnabled || excludeRecipe.IsChecked == true)
                throw new Exception("RecipeNo 为空时不能启用反向筛选");
            Part<TextBox>("DestinationBox").Text = Path.GetTempPath();
            // Selecting a folder normally calls UpdateButtons after assigning the path.
            window.GetType().GetMethod("UpdateButtons", flags)!.Invoke(window, null);
            if (!CanExport()) throw new Exception("初次查询成功后应允许导出");

            string previousStatus = Part<TextBlock>("OperationStatus").Text;
            Part<TextBlock>("OperationStatus").Text = "正在导出";
            Part<TextBlock>("OperationStatus").Tag = "测试来源 · 当前图片.jpg";
            var field = Part<Border>("OperationField");
            var tooltip = field.ToolTip as ToolTip ?? new ToolTip { Content = field.ToolTip };
            tooltip.PlacementTarget = field;
            tooltip.IsOpen = true;
            try
            {
                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                string text = ((TextBlock)tooltip.Content).Text;
                if (!text.Contains("正在导出") || !text.Contains("当前图片.jpg") || !text.Contains(Path.GetTempPath()))
                    throw new Exception("NG 导出状态悬停必须显示状态、当前图片及目录，不能出现空白小条：" + text);
                Part<TextBlock>("OperationStatus").Tag = "测试来源 · 下一张图片.jpg";
                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                if (!((TextBlock)tooltip.Content).Text.Contains("下一张图片.jpg"))
                    throw new Exception("悬停打开期间应继续更新当前图片");
            }
            finally { tooltip.IsOpen = false; }
            Part<TextBlock>("OperationStatus").Text = previousStatus;
            Part<TextBlock>("OperationStatus").Tag = "";

            Part<TextBox>("EquipmentNo").Text = "E";
            await Task.Delay(120);
            Part<TextBox>("EquipmentNo").Text = "EQ";
            await Task.Delay(120);
            if (listener.Pending() || CanExport() || Total() != "3")
                throw new Exception("文本防抖期间应保留统计、禁用导出且不提前请求");
            Part<TextBox>("EquipmentNo").Text = "EQ9";
            var typed = await Receive();
            if (typed.Filter.EquipmentNo != "EQ9" || !Part<Grid>("Filters").IsEnabled)
                throw new Exception("应查询最终文本且查询期间允许继续修改筛选");

            Part<ComboBox>("EquipmentType").SelectedIndex = 2;
            var latest = await Receive();
            if (latest.Filter.EquipmentType != "9100") throw new Exception("机型选定后应自动查询");
            await Finish(latest, 2);
            await Wait(() => Total() == "2" && CanExport());
            try { await Finish(typed, 8); } catch (IOException) { } catch (SocketException) { }
            await Task.Delay(150);
            if (Total() != "2") throw new Exception("被替换查询的迟到结果不能覆盖新统计");

            Part<DatePicker>("StartDate").SelectedDate = DateTime.Today.AddDays(-2);
            var date = await Receive();
            if (date.Filter.StartDate != DateTime.Today.AddDays(-2)) throw new Exception("日期选定后应自动查询");
            await Wire.WriteAsync(date.Client.GetStream(), new RemoteResponse(false, "测试查询失败"), default);
            await Wait(() => Part<TextBlock>("OperationStatus").Text.Contains("查询失败"));
            if (Total() != "2" || CanExport()) throw new Exception("查询失败应保留上次统计但不能导出旧数据");

            Part<TextBox>("RecipeNo").Text = "R9";
            Part<TextBox>("RecipeNo").RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,
                PresentationSource.FromVisual(window)!, 0, Key.Enter) { RoutedEvent = Keyboard.KeyDownEvent });
            var enter = await Receive();
            if (((System.Windows.Threading.DispatcherTimer)window.GetType().GetField("queryTimer", flags)!.GetValue(window)!).IsEnabled
                || Part<TextBox>("RecipeNo").Text != "R9") throw new Exception("Enter 应立即查询当前条件并停止防抖计时");
            await Finish(enter, 4);
            await Wait(() => Total() == "4" && CanExport());
            await Task.Delay(650);
            if (listener.Pending()) throw new Exception("Enter 查询后不能再触发防抖重复请求");

            if (!excludeRecipe.IsEnabled) throw new Exception("Recipe 有内容时应允许切换反向筛选");
            excludeRecipe.IsChecked = true;
            excludeRecipe.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            var excluded = await Receive();
            if (CanExport() || Total() != "4") throw new Exception("切换模式应保留旧统计并禁用导出，直到新结果返回");
            await Finish(excluded, 2);
            await Wait(() => Total() == "0" && !Part<Button>("CancelButton").IsVisible);
            if (CanExport()) throw new Exception("反向筛选后不应导出被排除的 Recipe");

            string directory = Part<TextBox>("DestinationBox").Text;
            Click("ResetButton");
            var reset = await Receive();
            if (reset.Filter.StartDate != DateTime.Today.AddDays(-1) || reset.Filter.EndDate != reset.Filter.StartDate
                || reset.Filter.EquipmentType.Length != 0 || reset.Filter.EquipmentNo.Length != 0 || reset.Filter.RecipeNo.Length != 0
                || Part<TextBox>("DestinationBox").Text != directory)
                throw new Exception("重置应恢复昨天与空筛选，并保留导出目录");
            if (excludeRecipe.IsChecked == true || excludeRecipe.IsEnabled)
                throw new Exception("重置必须关闭反向模式，空 Recipe 时开关应禁用");
            await Finish(reset, 1);
            await Wait(() => Total() == "1" && CanExport());
            await Task.Delay(650);
            if (listener.Pending()) throw new Exception("重置多个条件只能合并查询一次");

            Part<TextBox>("EquipmentNo").Text = "cancel";
            Click("CancelButton");
            await Task.Delay(650);
            if (listener.Pending() || CanExport() || Total() != "1") throw new Exception("防抖等待时取消应停止查询并保留旧统计");
            Click("QueryButton");
            var cancelled = await Receive();
            Click("CancelButton");
            await Wait(() => !Part<Button>("CancelButton").IsVisible);
            if (CanExport() || Total() != "1") throw new Exception("取消进行中的查询不能恢复旧条件导出");
            if (await cancelled.Client.GetStream().ReadAsync(new byte[1]).AsTask().WaitAsync(TimeSpan.FromSeconds(3)) != 0)
                throw new Exception("取消查询必须释放网络连接");

            Click("QueryButton");
            var closing = await Receive();
            window.Close();
            if (await closing.Client.GetStream().ReadAsync(new byte[1]).AsTask().WaitAsync(TimeSpan.FromSeconds(3)) != 0)
                throw new Exception("关窗必须取消查询并释放网络连接");
            Console.WriteLine("通过：NG 导出自动查询、防抖、Enter、重置、失败保留、迟到结果和取消/关窗资源释放");
        }
        finally
        {
            window.Close();
            listener.Stop();
            foreach (var peer in peers) peer.Dispose();
        }
    }

    private static async Task Wait(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        while (!condition()) await Task.Delay(20, timeout.Token);
    }
}
