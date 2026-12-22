extern alias RemoteClient;
extern alias RemoteServer;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Transfer.Core.Remote;
using ClientWindow = RemoteClient::RemoteFiles.Client.MainWindow;
using OracleDiagnostics = RemoteServer::RemoteFiles.Server.OracleAnnotationDiagnostics;
using OracleSettings = RemoteServer::RemoteFiles.Server.NgFilterSettings;
using OracleRepository = RemoteServer::RemoteFiles.Server.OracleFailureAnalysisRepository;
using OracleSql = RemoteServer::RemoteFiles.Server.OracleAnnotationSql;

internal static partial class RemoteWindowChecks
{
    private static async Task CheckAnnotationReportWindowAsync(string temp)
    {
        string root = Path.Combine(temp, "annotation-report");
        var today = DateTime.Today;
        string day = today.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        var previousDay = today.AddDays(-1);
        string previous = previousDay.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        string standard = $"A6-DPQG-101/{day}/616";
        string ds = $"DS616/A6-DPQG-102/SaveImages/{day}/181_9";
        string previousStandard = $"A6-DPQG-101/{previous}/181_9";
        Directory.CreateDirectory(root);

        var repository = new JsonAnnotationRepository(Path.Combine(temp, "report-annotations.json"));
        await repository.AddDictionaryItemAsync(AnnotationDictionaryKind.Category, "字典独有归类");
        var later = new DateTime(2026, 11, 23, 10, 0, 0);
        await repository.SaveAsync(new(ds, "A6-DPQG-102", "DS616", today, "181_9", "图像模糊", "复核",
            "补充备注", "测试员乙", later, "screen.png"));
        await repository.SaveAsync(new(standard, "A6-DPQG-101", "AR7000", today, "616", "尺寸偏差", "厂内处理",
            "首条备注", "测试员甲", later.AddMinutes(-1), "screen.png"));
        await repository.SaveAsync(new(previousStandard, "A6-DPQG-101", "AR7000", previousDay, "181_9", "历史分类", "复核",
            "昨日标注", "测试员甲", later.AddDays(-1)));
        await repository.SaveAsync(new($"DS616/A6-DPQG-102/SaveImages/{previous}/181_9", "A6-DPQG-102", "DS616",
            previousDay, "181_9", "历史分类", "复核", "目录已归档", "测试员甲", later.AddDays(-1).AddMinutes(-1)));

        var gated = new GatedAnnotationRepository(repository)
        {
            Statistics = date => date == previousDay ? [new("616", 1, 3), new("AR7000", 7, 0)]
                : date == today ? [new("616", 2, 4), new("9100", 0, 5)] : []
        };
        await using var service = new RemoteFileService(root, gated);
        service.Start(0);
        var client = new ClientWindow(Path.Combine(temp, "annotation-report-client.json"));
        Prepare(client);
        client.Show();
        try
        {
            ((TextBox)client.FindName("EndpointBox")).Text = $"127.0.0.1:{service.Port}";
            Click(client, "ConnectButton");
            await WaitAsync(() => client.FindName("Browser") is not null
                && ((TextBlock)client.FindName("StatusText")).Text.StartsWith("已连接")
                && ((Button)client.FindName("ConnectButton")).IsEnabled);
            var open = FindButton(client, "标注报表") ?? throw new Exception("快速访问应提供标注报表入口");
            open.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var report = client.OwnedWindows.OfType<Window>().Single(window => window.Title.Contains("标注报表"));
            var grid = (DataGrid)report.FindName("ReportGrid");
            var query = (Button)report.FindName("QueryButton");
            await WaitAsync(() => query.IsEnabled);
            if (report.FindName("StartDate") is not DatePicker dateInput || report.FindName("EndDate") is not DatePicker endDate)
                throw new Exception("报表日期应通过日历控件选择");
            if (dateInput.SelectedDate != previousDay || endDate.SelectedDate != previousDay || grid.Items.Count != 2)
                throw new Exception("报表应默认只查询昨天的对线记录");
            var statistics = (ItemsControl)report.FindName("EquipmentStatistics");
            var statisticsDate = (TextBlock)report.FindName("StatisticsDate");
            await WaitAsync(() => statistics.Items.Count == 2);
            if (statistics.Items[0] is not RemoteAnnotationStatistics { EquipmentType: "616", Annotated: 1, Unannotated: 3 }
                || statistics.Items[1] is not RemoteAnnotationStatistics { EquipmentType: "AR7000", Annotated: 7, Unannotated: 0 }
                || statisticsDate.Text != $"{previousDay:yyyy-MM-dd}")
                throw new Exception("报表统计应默认与报表日期一致，加载昨天的各机型批次数");
            report.UpdateLayout();
            var statisticLabels = FindTextBlocks(statistics).Select(label => label.Text).ToArray();
            var legend = (FrameworkElement)report.FindName("StatisticsLegend");
            var legendLabels = FindTextBlocks(legend).Select(label => label.Text).ToArray();
            if (!statisticLabels.Contains("1") || !statisticLabels.Contains("3")
                || !legendLabels.SequenceEqual(new[] { "已标注", "未标注" }))
                throw new Exception("统计行应分机型显示而且只保留一份图例");
            var viewport = (ScrollViewer)report.FindName("StatisticsScroll");
            if (statistics.ItemContainerGenerator.ContainerFromIndex(0) is not FrameworkElement firstStatistic
                || Math.Abs(firstStatistic.ActualWidth * statistics.Items.Count - viewport.ViewportWidth) > 2)
                throw new Exception("机型分栏应等宽铺满统计行");
            endDate.SelectedDate = today;
            query.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitAsync(() => query.IsEnabled);
            if (grid.Items.Count != 4)
                throw new Exception("共享根目录为空时，报表仍应读取全部机台及已归档目录的标注");
            if (statisticsDate.Text != $"{previousDay:yyyy-MM-dd} 至 {today:yyyy-MM-dd}"
                || !statistics.Items.Cast<RemoteAnnotationStatistics>().SequenceEqual(new[]
                {
                    new RemoteAnnotationStatistics("616", 3, 7), new("9100", 0, 5), new("AR7000", 7, 0)
                }))
                throw new Exception("报表统计应按机型汇总开始和结束日期内的每日批次数");
            var notes = grid.Items.Cast<RemoteAnnotation>().Select(row => row.Note).ToArray();
            if (!notes.SequenceEqual(new[] { "补充备注", "首条备注", "昨日标注", "目录已归档" }))
                throw new Exception("报表应汇总普通机台和 616 机台的历史记录，按分析时间倒序，保留备注");
            if (grid.Columns.Count != 9 || !grid.IsReadOnly)
                throw new Exception("报表应提供九个只读列");
            if (grid.SelectionUnit != DataGridSelectionUnit.FullRow)
                throw new Exception("报表应支持整行选中");
            report.UpdateLayout();
            var firstRow = grid.Items[0];
            var secondRow = grid.Items[1];
            if (grid.Columns[5].GetCellContent(secondRow) is not TextBox { IsReadOnly: true } dateText
                || dateText.Text != "2026-11-23 09:59:00")
                throw new Exception("分析日期应可选中文字，并保持报表日期格式");
            var originalClipboard = Clipboard.GetDataObject();
            try
            {
                void MouseOnText(RoutedEvent action) => dateText.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                {
                    RoutedEvent = action
                });

                grid.SelectedItem = firstRow;
                MouseOnText(UIElement.PreviewMouseLeftButtonDownEvent);
                // The native cell selects on press before the grid sees the bubbling event.
                grid.SelectedItem = secondRow;
                grid.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                {
                    RoutedEvent = UIElement.MouseLeftButtonDownEvent
                });
                dateText.Select(0, 16);
                MouseOnText(Mouse.MouseUpEvent);
                ApplicationCommands.Copy.Execute(null, dateText);
                if (grid.SelectedItem != firstRow || Clipboard.GetText() != "2026-11-23 09:59")
                    throw new Exception("复制部分文字时应保留之前选中的行，且只复制选中的字符");

                MouseOnText(UIElement.PreviewMouseLeftButtonDownEvent);
                dateText.Select(0, 0);
                MouseOnText(Mouse.MouseUpEvent);
                ApplicationCommands.Copy.Execute(null, grid);
                var copiedRow = Clipboard.GetText().TrimEnd('\r', '\n').Split('\t');
                if (grid.SelectedItem != secondRow || copiedRow.Length != 9 || copiedRow[1] != "A6-DPQG-101")
                    throw new Exception("单击应切换整行选中，且支持整行复制");
                if (grid.ItemContainerGenerator.ContainerFromItem(secondRow) is not DataGridRow selectedRow
                    || !Equals(selectedRow.Background, report.FindResource("SelectionBrush")))
                    throw new Exception("整行选中后应使用主题选中底色");
            }
            finally
            {
                grid.UnselectAll();
                if (originalClipboard is null) Clipboard.Clear();
                else Clipboard.SetDataObject(originalClipboard);
            }
            var filters = (FrameworkElement)report.FindName("Filters");
            report.UpdateLayout();
            if (((FrameworkElement)report.FindName("Pager")).ActualHeight > 26.5)
                throw new Exception("报表分页控件应使用紧凑高度");
            foreach (var control in new Control[] { dateInput, endDate, query, (TextBox)report.FindName("DeviceFilter"), (ComboBox)report.FindName("TypeFilter") })
                if (Math.Abs(control.ActualHeight - 32) > 0.75)
                    throw new Exception($"报表筛选控件高度不一致 {control.Name} {control.ActualHeight}");
            ServerTabsChecks.CaptureStandalone(report, "report.png");
            double wideFilterWidth = filters.ActualWidth;
            if (Math.Abs(wideFilterWidth - grid.ActualWidth) > 0.5
                || Math.Abs(query.TranslatePoint(new Point(query.ActualWidth, 0), filters).X - wideFilterWidth) > 0.5)
                throw new Exception("宽窗口中筛选行应铺满表格宽度，查询按钮贴齐右侧");
            report.Width = report.MinWidth;
            report.UpdateLayout();
            ServerTabsChecks.CaptureStandalone(report, "report-narrow.png");
            dateInput.ApplyTemplate();
            if (dateInput.DisplayDateEnd != today || endDate.DisplayDateEnd != today
                || dateInput.Template.FindName("PART_TextBox", dateInput) is not TextBox { Visibility: Visibility.Collapsed }
                || dateInput.Template.FindName("PART_Button", dateInput) is not Button calendarButton)
                throw new Exception("日期应通过日历选择，且不能选择未来日期");
            calendarButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (!dateInput.IsDropDownOpen)
                throw new Exception("点击日期控件应打开日历");
            dateInput.IsDropDownOpen = false;
            var type = (ComboBox)report.FindName("TypeFilter");
            var person = (ComboBox)report.FindName("OperatorFilter");
            var category = (ComboBox)report.FindName("CategoryFilter");
            var queryPosition = query.TranslatePoint(new Point(), filters);
            if (FindTextBlock(report, "自动对线失败原因分析表") is not null
                || dateInput.ActualWidth > 120 || filters.ActualHeight > 56
                || Math.Abs(dateInput.TranslatePoint(new Point(), filters).Y - queryPosition.Y) > 0.5
                || Math.Abs(queryPosition.X + query.ActualWidth - filters.ActualWidth) > 0.5
                || Math.Abs(filters.ActualWidth - grid.ActualWidth) > 0.5 || filters.ActualWidth >= wideFilterWidth)
                throw new Exception("报表应在最小宽度下将筛选控件和查询按钮放在同一行");
            type.ApplyTemplate();
            if (type.Template.FindName("Chrome", type) is not Border { CornerRadius.TopLeft: > 0 }
                || new[] { type, person, category }.Any(filter => filter.IsEditable))
                throw new Exception("报表下拉应使用资源管理器的圆角模板，且只能选择列表选项");
            if (ScrollViewer.GetHorizontalScrollBarVisibility(grid) != ScrollBarVisibility.Disabled
                || grid.Columns.Any(column => !column.Width.IsStar))
                throw new Exception("报表列应按可用宽度分配，无须横向滚动");

            open.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (client.OwnedWindows.OfType<Window>().Count(window => window.Title.Contains("标注报表")) != 1)
                throw new Exception("重复打开应复用同一报表窗口");
            if (!type.Items.Contains("616") || type.Items.Contains("DS616"))
                throw new Exception("设备类型列表应统一显示 616");
            type.SelectedItem = "616";
            query.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitAsync(() => query.IsEnabled && grid.Items.Count == 2);
            if (grid.Items.Cast<RemoteAnnotation>().Any(row => row is not { EquipmentNo: "A6-DPQG-102", EquipmentType: "616" }))
                throw new Exception("选择 616 应匹配历史 DS616 记录，并在表格中显示 616");
            type.SelectedItem = "全部";
            person.SelectedItem = "测试员甲";
            query.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitAsync(() => query.IsEnabled && grid.Items.Count == 3);
            if (grid.Items[0] is not RemoteAnnotation { EquipmentNo: "A6-DPQG-101", Note: "首条备注" })
                throw new Exception("分析人员筛选应保留匹配的标注");

            dateInput.SelectedDate = previousDay;
            query.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitAsync(() => query.IsEnabled && grid.Items.Count == 3);
            if (!grid.Items.Cast<RemoteAnnotation>().Any(row => row.Note == "昨日标注")
                || !grid.Items.Cast<RemoteAnnotation>().Any(row => row.Note == "目录已归档"))
                throw new Exception("报表应包含指定日期范围内已归档目录的记录");

            await WaitAsync(() => category.Items.Contains("字典独有归类"));
            var emptyDay = today.AddDays(-7);
            dateInput.SelectedDate = endDate.SelectedDate = emptyDay;
            query.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitAsync(() => query.IsEnabled && grid.Items.Count == 0);
            if (!type.Items.Contains("AR7000") || !type.Items.Contains("616") || !person.Items.Contains("测试员甲")
                || !category.Items.Contains("字典独有归类") || !category.Items.Contains("全部"))
                throw new Exception("空结果应保留已载入的设备类型、人员和归类选项");

            dateInput.SelectedDate = today;
            query.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (!((TextBlock)report.FindName("ReportStatus")).Text.Contains("最多 31 天"))
                throw new Exception("报表应验证结束日期");
            endDate.SelectedDate = today;
            person.SelectedItem = "全部";
            for (int i = 0; i < 51; i++)
                await repository.SaveAsync(new(standard, "A6-DPQG-101", "AR7000", today, "616", "尺寸偏差", "厂内处理",
                    $"分页记录 {i}", "测试员甲", later.AddHours(1).AddMinutes(i), "screen.png"));
            query.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitAsync(() => query.IsEnabled);
            if (grid.Items.Count != 50 || grid.Items[0] is not RemoteAnnotation { Note: "分页记录 50" })
                throw new Exception("报表默认每页显示 50 条，跨页保持分析时间倒序");
            Click(report, "NextPageButton");
            if (grid.Items.Count != 3 || grid.Items[0] is not RemoteAnnotation { Note: "分页记录 0" })
                throw new Exception("下一页应显示剩余记录");
            ((ComboBox)report.FindName("PageSize")).SelectedItem = 100;
            if (grid.Items.Count != 53 || grid.Items[0] is not RemoteAnnotation { Note: "分页记录 50" })
                throw new Exception("更改每页条数应回到第一页");
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var canceled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            gated.BeforeReportAsync = async ct =>
            {
                started.TrySetResult();
                try { await release.Task.WaitAsync(ct); }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    canceled.TrySetResult();
                    throw;
                }
            };
            try
            {
                dateInput.SelectedDate = previousDay;
                Click(report, "QueryButton");
                var progress = (ProgressBar)report.FindName("LoadProgress");
                var cancel = (Button)report.FindName("CancelQuery");
                var status = (TextBlock)report.FindName("ReportStatus");
                await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
                await WaitAsync(() => progress.IsVisible && progress.IsIndeterminate && status.Text.Contains("服务端"));
                if (query.IsEnabled || !cancel.IsEnabled || grid.Items.Count != 53)
                    throw new Exception("慢查询应显示查询进度，保留已有结果并允许取消");
                Click(report, "CancelQuery");
                await canceled.Task.WaitAsync(TimeSpan.FromSeconds(5));
                await WaitAsync(() => query.IsEnabled && !progress.IsVisible);
                if (!status.Text.Contains("查询已取消") || grid.Items.Count != 53
                    || statisticsDate.Text != $"{today:yyyy-MM-dd}" || statistics.Items.Count != 2)
                    throw new Exception("取消应收起进度并保留上一批表格和统计结果");
            }
            finally { release.TrySetResult(); }
            report.Close();
        }
        finally { await CloseAsync(client); }
        await CheckOracleDiagnosticRulesAsync();
        Console.WriteLine("通过：标注报表日历、只选下拉、单行布局、616 筛选、分页、加载进度和取消");
    }
    private static async Task CheckOracleDiagnosticRulesAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var json = new OracleDiagnostics(null, null, false);
        if (json.Snapshot().StorageMode != "本地 JSON" || (await json.VerifyAsync(timeout.Token)).Status != "不适用")
            throw new Exception("JSON 模式应跳过 Oracle 探测");
        var settings = new OracleSettings("User Id=example;Password=private-test-value");
        var repository = new OracleRepository(settings);
        if (new OracleDiagnostics(settings, repository, true).Snapshot().SqlTemplates.Length != 0)
            throw new Exception("SQL 默认不应开放");
        var sql = new OracleDiagnostics(settings with { ExposeAnnotationSqlTemplates = true }, repository, true).Snapshot();
        if (!sql.SqlTemplates.Any(item => item.Sql == OracleSql.UpdateSelectedResult("{Result 主键表达式}"))
            || System.Text.Json.JsonSerializer.Serialize(sql).Contains("private-test-value", StringComparison.Ordinal))
            throw new Exception("诊断应返回业务模板，摘要不得包含连接串");
        const string keyExpression = """RAWTOHEX("Id")""";
        string reportSql = OracleSql.SelectReport("RCMDB.AUTOLINEFAILUREANALYSISLOG", false);
        var filter = new RemoteAnnotationReportFilter("AR7000", "181_3", "x' OR 1=1 --", "模糊");
        string filteredSql = OracleSql.SelectReport("RCMDB.AUTOLINEFAILUREANALYSISLOG", true, filter);
        using (var parameters = new Oracle.ManagedDataAccess.Client.OracleCommand())
        {
            OracleRepository.BindReportFilters(parameters, filter);
            if (filteredSql.Contains(filter.Person, StringComparison.Ordinal)
                || !new[] { ":pType", ":pBatchFilter", ":pPerson", ":pCategory" }.All(name => filteredSql.Contains(name, StringComparison.Ordinal))
                || parameters.Parameters.Count != 4 || !Equals(parameters.Parameters["pPerson"].Value, filter.Person))
                throw new Exception("报表筛选必须绑定参数，不得拼接用户输入");
        }
        string rangeSql = OracleSql.SelectStatistics("RCMDB.AUTOLINEFAILUREANALYSISLOG");
        if (!rangeSql.Contains("TRUNC(\"AlignmentStartTime\") AS batch_day", StringComparison.Ordinal)
            || !rangeSql.Contains("TRUNC(\"AUTOLINE_DATE\") AS batch_day", StringComparison.Ordinal)
            || !rangeSql.Contains("m.batch_day = n.batch_day", StringComparison.Ordinal))
            throw new Exception("范围统计必须按机台、日期、完整批次分组关联，不能合并跨日同名批次");
        if (!reportSql.Contains("""WHERE "AUTOLINE_DATE" >= :pStart AND "AUTOLINE_DATE" < :pEnd""", StringComparison.Ordinal)
            || reportSql.Contains(":pEquipment", StringComparison.Ordinal)
            || !OracleSql.SelectReport("RCMDB.AUTOLINEFAILUREANALYSISLOG", true)
                .Contains("""INSTR(UPPER("EQP_ID"), UPPER(:pEquipment)) > 0""", StringComparison.Ordinal))
            throw new Exception("Oracle 报表应按对线日期区间查询全表，设备搜索通过绑定参数匹配");
        const string displayedKey = "{Result 主键表达式}";
        if (!sql.SqlTemplates.Any(item => item.Operation == "结果定位" && item.Sql.EndsWith(
                $"""ORDER BY "AlignmentStartTime" DESC, {displayedKey} DESC FETCH FIRST 1 ROW ONLY""", StringComparison.Ordinal)))
            throw new Exception("标注窗口应按对线开始时间和主键确定最新一条 NG 记录");
        string update = OracleSql.UpdateSelectedResult(keyExpression);
        string edit = OracleSql.UpdateAnnotation("RCMDB.AUTOLINEFAILUREANALYSISLOG");
        string lockAnnotation = OracleSql.LockAnnotationForUpdate("RCMDB.AUTOLINEFAILUREANALYSISLOG");
        if (!edit.EndsWith("""SET "FAIL_TYPE" = :pType, "FAIL_HANDLE_SOLUTION" = :pPlan, "EXTEND_FIELD1" = :pNote WHERE "ID" = :pId""", StringComparison.Ordinal)
            || !lockAnnotation.Contains("""LOWER(:pDir) AND "ID" = :pId FOR UPDATE""", StringComparison.Ordinal))
            throw new Exception("Oracle 应按批次、图片路径和记录 ID 加锁，且只更新可编辑的三个字段");
        string lockResult = OracleSql.LocateResult(keyExpression, lockRow: true, byId: true);
        if (!update.Contains($"{keyExpression} = :id", StringComparison.Ordinal)
            || update.Contains($"{keyExpression} <> :id", StringComparison.Ordinal)
            || !lockResult.EndsWith($"{keyExpression} = :id FOR UPDATE", StringComparison.Ordinal))
            throw new Exception("有明确 Result ID 时应仅按该 ID 和批次条件定位目标");

        var metadata = new Dictionary<(string, string), List<OracleDiagnostics.Column>>();
        var absent = OracleDiagnostics.ValidateMetadata(metadata);
        if (absent.Status != "失败" || absent.Tables.Any(row => row.ActualName is not null))
            throw new Exception("缺表应标记失败，不应冒充实际表");
        var key = ("RCMDB", "ProjectRpaAutoAlignmentResults");
        metadata[key] = [new("Id", "RAW", 16, 0, true, false)];
        if (OracleDiagnostics.ValidateMetadata(metadata).Tables[0].Details?.Contains("缺少列", StringComparison.Ordinal) != true)
            throw new Exception("缺少必要列时应明确指出");
        metadata[key].AddRange(
        [
            new("EquipmentNo", "NVARCHAR2", 100, 50, false, true),
            new("AlignmentResult", "NVARCHAR2", 100, 50, false, true),
            new("AlignmentStartTime", "TIMESTAMP", 11, 0, false, true),
            new("Parameter2", "NVARCHAR2", 100, 50, false, true),
            new("Parameter3", "NVARCHAR2", 4000, 2000, false, true)
        ]);
        metadata[("RCMDB", "RpaDataItemDetails")] = [new("Id", "RAW", 16, 0, true, false)];
        if (OracleDiagnostics.ValidateMetadata(metadata).Tables[0] is not { ValidationState: "通过", Details: var detail }
            || detail?.Contains("NVARCHAR2(2000)", StringComparison.Ordinal) != true)
            throw new Exception("应识别 Result 的单列主键和列型");
        metadata[key].Add(new("OtherKey", "NUMBER", 22, 0, true, false));
        if (OracleDiagnostics.ValidateMetadata(metadata).Tables[0].ValidationState != "失败")
            throw new Exception("复合主键应标记为不兼容");
    }
}
