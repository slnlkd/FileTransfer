using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Serilog;
using Transfer.Core.Remote;

namespace RemoteFiles.Desktop;

/// <summary>右侧标注表单。负责布局、弹层与焦点，业务和异步状态由 Model 管理。</summary>
public sealed class AnnotationPanel : UserControl, IDisposable
{
    private readonly AnnotationViewModel model;
    private readonly Func<Task<bool>>? showAnnotatedImages;
    private bool disposed, loadingDictionary;
    private readonly List<Button> dictionaryEditors = [];
    private WrapPanel? remarkTags;
    private ScrollViewer? remarkScroll;
    private Button? categoryPicker, planPicker, submitButton, revokeButton, annotationHistoryButton;
    private TextBlock? categoryLabel, planLabel, annotationImageName, annotationError, annotationHint;
    private System.Windows.Shapes.Path? annotationStatus;
    private TextBlock? annotationContext, annotationPosition;
    private TextBox? remarkFilter;
    private Grid? remarkFilterHost;
    private RemoteDictionaryItem[] remarkItems = [];
    private readonly TextBlock annotationImageDate = new()
    {
        FontSize = 11, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center
    };
    private RotateTransform? annotationHistoryChevron;
    private StackPanel? annotationHistory;
    private TextBox? noteBox, operatorBox;
    private Popup? pickerPopup;
    public AnnotationViewModel Model => model;
    public event Action<AnnotationWriteKind>? WriteSucceeded;

    public AnnotationPanel(AnnotationViewModel model, ResourceDictionary resources, Func<Task<bool>>? showAnnotatedImages = null)
    {
        this.model = model;
        this.showAnnotatedImages = showAnnotatedImages;
        Resources = resources;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        Focusable = false;
        FocusVisualStyle = null;
        Content = BuildAnnotationSide((Brush)FindResource("HairlineBrush"));
        model.PropertyChanged += ModelChanged;
        model.WriteSucceeded += Written;
        UpdateCurrentAnnotationStatus();
        UpdateActionAvailability();
        UpdateError();
    }
    private Binding DraftBinding(string property) => new(property)
    {
        Source = model, Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged
    };
    private Style? ThemeStyle(string key) => TryFindResource(key) as Style;
    public void SelectImage(RemoteEntry image, int position, int total)
    {
        if (pickerPopup is not null) pickerPopup.IsOpen = false;
        annotationImageName!.ToolTip = image.Name;
        annotationImageDate.Text = FormattableString.Invariant($"{image.CreatedLocal:yyyy-MM-dd HH:mm:ss}");
        annotationImageDate.ToolTip = annotationImageDate.Text;
        if (annotationPosition is not null)
        {
            annotationPosition.Text = total > 0 ? $"{position} / {total}" : "";
            annotationPosition.ToolTip = total > 0 ? $"第 {position} / {total} 张" : null;
            annotationPosition.Visibility = total > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        model.SelectImage(image.Name);
    }
    public async Task LoadAsync()
    {
        loadingDictionary = true;
        UpdateActionAvailability();
        RefreshDictionaryHint();
        try { await model.LoadDictionaryAsync(); }
        finally
        {
            loadingDictionary = false;
            if (!disposed) UpdateActionAvailability();
        }
        if (disposed) return;
        RefreshDictionaryHint();
        Log.Information("标注字典加载完成；归类 {Categories}，方案 {Plans}，备注标签 {Remarks}",
            model.Dictionary.Categories.Length, model.Dictionary.Plans.Length, model.Dictionary.Remarks.Length);
    }
    private void ModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (disposed) return;
        switch (e.PropertyName)
        {
            case nameof(AnnotationViewModel.Category):
                UpdatePickerLabel(categoryLabel!, model.Category, "请选择异常归类");
                break;
            case nameof(AnnotationViewModel.Plan):
                UpdatePickerLabel(planLabel!, model.Plan, "请选择异常处理方案");
                break;
            case nameof(AnnotationViewModel.History):
                UpdateCurrentAnnotationStatus();
                UpdateActionAvailability();
                UpdateError();
                break;
            case nameof(AnnotationViewModel.IsWriting):
                UpdateCurrentAnnotationStatus();
                break;
            case nameof(AnnotationViewModel.Dictionary): RefreshRemarkTags(); RefreshDictionaryHint(); break;
            case nameof(AnnotationViewModel.Error):
                UpdateError();
                break;
            case nameof(AnnotationViewModel.IsBusy):
            case nameof(AnnotationViewModel.IsDirty):
            case nameof(AnnotationViewModel.IsConnectionLost):
                UpdateActionAvailability();
                break;
        }
    }
    private void UpdateActionAvailability()
    {
        bool available = !model.IsConnectionLost;
        bool canChoose = available && !model.IsBusy && !loadingDictionary;
        categoryPicker!.IsEnabled = planPicker!.IsEnabled = canChoose;
        foreach (var button in dictionaryEditors) button.IsEnabled = canChoose;
        operatorBox!.IsReadOnly = model.IsEditing || model.IsWriting || !available;
        noteBox!.IsReadOnly = model.IsWriting || !available;
        revokeButton!.IsEnabled = available && !model.IsBusy && model.TargetError is null;
        submitButton!.IsEnabled = available && !model.IsBusy && (model.IsEditing ? model.IsDirty : model.TargetError is null && !loadingDictionary);
    }

    private void UpdateError()
    {
        annotationError!.Text = (model.IsEditing ? null : model.TargetError) ?? model.Error;
        annotationError.Visibility = annotationError.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void RefreshDictionaryHint()
    {
        bool empty = model.Dictionary.Categories.Length == 0 && model.Dictionary.Plans.Length == 0;
        annotationHint!.Text = loadingDictionary ? "正在读取标注字典…"
            : empty ? "服务端未配置标注字典（RpaDataItems / RpaDataItemDetails），下拉暂时为空。" : "";
        annotationHint.Visibility = annotationHint.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
    private void Written(AnnotationWriteKind kind) => WriteSucceeded?.Invoke(kind);
    private Task SubmitAnnotationAsync() => WriteAsync(model.IsEditing ? AnnotationWriteKind.Edit : AnnotationWriteKind.Submit);
    private Task RevokeAnnotationAsync() => WriteAsync(AnnotationWriteKind.Revoke);
    private async Task WriteAsync(AnnotationWriteKind kind)
    {
        if (model.IsBusy || disposed || (loadingDictionary && kind == AnnotationWriteKind.Submit)) return;
        bool success = kind == AnnotationWriteKind.Revoke ? await model.RevokeAsync() : await model.SubmitAsync();
        if (success || disposed || model.Error.Length == 0) return;
        FrameworkElement? field = model.ErrorField switch
        {
            nameof(AnnotationViewModel.Category) => categoryPicker,
            nameof(AnnotationViewModel.Plan) => planPicker,
            nameof(AnnotationViewModel.Operator) => operatorBox,
            nameof(AnnotationViewModel.Note) => noteBox,
            _ => null
        };
        field?.BringIntoView(); field?.Focus();
        if (field is null)
        {
            string failure = kind switch { AnnotationWriteKind.Edit => "修改失败", AnnotationWriteKind.Revoke => "撤销失败", _ => "提交失败" };
            Log.Warning("{Operation}；图片 {ImageName}；原因 {Error}", failure, model.ImageName, model.Error);
            Toast.Show(Window.GetWindow(this), failure + "：" + model.Error, ToastKind.Danger, 3200);
        }
    }
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        model.PropertyChanged -= ModelChanged;
        model.WriteSucceeded -= Written;
        if (pickerPopup is not null) pickerPopup.IsOpen = false;
        model.Dispose();
    }

    private Border BuildAnnotationSide(Brush line)
    {
        var stack = new StackPanel { Margin = new Thickness(12, 0, 12, 12) };
        stack.Children.Add(BuildAnnotationStatusCard(line));

        stack.Children.Add(FieldLabel("异常归类", 16));
        (categoryPicker, categoryLabel) = CreatePicker("请选择异常归类");
        stack.Children.Add(CreatePickerRow(categoryPicker, categoryLabel, AnnotationDictionaryKind.Category, "异常归类"));

        stack.Children.Add(FieldLabel("异常处理方案", 12));
        (planPicker, planLabel) = CreatePicker("请选择异常处理方案");
        stack.Children.Add(CreatePickerRow(planPicker, planLabel, AnnotationDictionaryKind.Plan, "异常处理方案"));

        const double remarkControlHeight = 26;
        var remarkHeader = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        remarkHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        remarkHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        remarkHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var remarkLabel = FieldLabel("备注（可选）", 0);
        remarkLabel.VerticalAlignment = VerticalAlignment.Center;
        remarkFilter = new TextBox
        {
            Height = remarkControlHeight, MinHeight = remarkControlHeight,
            FontSize = 11, Padding = new Thickness(22, 0, 6, 0),
            VerticalContentAlignment = VerticalAlignment.Center,
            Style = ThemeStyle("ToolbarTextInput"), ToolTip = "筛选备注标签"
        };
        System.Windows.Automation.AutomationProperties.SetName(remarkFilter, "过滤备注标签");
        var searchIcon = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M10.5,6.5 A4,4 0 1 1 2.5,6.5 A4,4 0 1 1 10.5,6.5 M9.2,9.2 L12.5,12.5"),
            StrokeThickness = 1.2, Width = 12, Height = 12, Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(7, 0, 0, 0), IsHitTestVisible = false
        };
        searchIcon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "MutedBrush");
        remarkFilterHost = new Grid
        {
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed
        };
        remarkFilterHost.Children.Add(remarkFilter);
        remarkFilterHost.Children.Add(searchIcon);
        remarkFilter.TextChanged += (_, _) => RenderRemarkTags();
        remarkHeader.Children.Add(remarkLabel);
        Grid.SetColumn(remarkFilterHost, 1);
        remarkHeader.Children.Add(remarkFilterHost);
        var addRemark = new Button
        {
            Content = new System.Windows.Shapes.Path { Data = (Geometry)FindResource("IconAddGeometry"), Style = ThemeStyle("IconGlyph") },
            Style = ThemeStyle("AnnotationFieldButton"),
            Height = remarkControlHeight,
            Padding = new Thickness(0), Margin = new Thickness(6, 0, 0, 0),
            ToolTip = "新增备注标签"
        };
        addRemark.SetResourceReference(WidthProperty, "FormControlHeight");
        System.Windows.Automation.AutomationProperties.SetName(addRemark, "新增备注标签");
        addRemark.Click += (_, _) => ShowDictionaryEditor(addRemark, null, AnnotationDictionaryKind.Remark, "备注标签");
        dictionaryEditors.Add(addRemark);
        Grid.SetColumn(addRemark, 2);
        remarkHeader.Children.Add(addRemark);
        stack.Children.Add(remarkHeader);
        remarkTags = new WrapPanel();
        const double remarkTagRowHeight = 32;
        const double remarkTagMaxHeight = 9 * remarkTagRowHeight;
        // 空间充足时显示九行；布局完成后按表单剩余高度收缩，优先保留下方输入框。
        remarkScroll = new ScrollViewer
        {
            Content = remarkTags, Height = remarkTagMaxHeight, Visibility = Visibility.Collapsed,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        System.Windows.Automation.AutomationProperties.SetName(remarkScroll, "备注标签列表");
        stack.Children.Add(remarkScroll);
        noteBox = new TextBox
        {
            Height = 60,
            Style = ThemeStyle("AnnotationFieldInput"),
            Margin = new Thickness(0, 6, 0, 0),
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalContentAlignment = VerticalAlignment.Top,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            MaxLength = AnnotationStore.NoteLimit
        };
        System.Windows.Automation.AutomationProperties.SetName(noteBox, "备注");
        noteBox.SetBinding(TextBox.TextProperty, DraftBinding(nameof(AnnotationViewModel.Note)));
        stack.Children.Add(noteBox);

        stack.Children.Add(FieldLabel("操作人", 12));
        operatorBox = new TextBox
        {
            Style = ThemeStyle("AnnotationFieldInput"),
            Margin = new Thickness(0, 6, 0, 0),
            Text = model.Operator
        };
        System.Windows.Automation.AutomationProperties.SetName(operatorBox, "操作人");
        operatorBox.SetBinding(TextBox.TextProperty, DraftBinding(nameof(AnnotationViewModel.Operator)));
        stack.Children.Add(operatorBox);

        submitButton = new Button
        {
            Content = "提交标注",
            MinWidth = 112,
            FontWeight = FontWeights.SemiBold,
            FocusVisualStyle = ThemeStyle("ButtonFocusVisualStyle"),
            Style = ThemeStyle("FormPrimaryButton")
        };
        submitButton.Click += async (_, _) => await SubmitAnnotationAsync();
        revokeButton = new Button
        {
            Content = "撤销标注",
            ToolTip = "删除当前图片的全部标注记录",
            MinWidth = 96,
            Margin = new Thickness(0, 0, 8, 0),
            FocusVisualStyle = ThemeStyle("ButtonFocusVisualStyle"),
            Style = ThemeStyle("FormDangerButton"),
            Visibility = Visibility.Collapsed
        };
        revokeButton.Click += async (_, _) => await RevokeAnnotationAsync();
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Children = { revokeButton, submitButton }
        };

        annotationError = new TextBlock
        {
            FontSize = 11,
            Margin = new Thickness(0, 0, 0, 8),
            MaxHeight = 60,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Visibility = Visibility.Collapsed
        };
        annotationError.SetBinding(ToolTipProperty, new Binding(nameof(TextBlock.Text)) { Source = annotationError });
        annotationError.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");

        annotationHint = new TextBlock { FontSize = 10, Margin = new Thickness(0, 10, 0, 0), TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        annotationHint.SetResourceReference(TextBlock.ForegroundProperty, "SubtleBrush");
        stack.Children.Add(annotationHint);

        var scroll = new ScrollViewer
        {
            Content = stack,
            FocusVisualStyle = null,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        void FitRemarkTags()
        {
            if (disposed || remarkScroll.Visibility != Visibility.Visible || scroll.ViewportHeight <= 0) return;
            // DesiredSize 包括表单边距及各字段实际高度，ViewportHeight 已扣除底部操作区。
            double fieldsHeight = stack.DesiredSize.Height - remarkScroll.DesiredSize.Height;
            double available = Math.Max(remarkTagRowHeight, scroll.ViewportHeight - fieldsHeight);
            double height = Math.Min(remarkTagMaxHeight, Math.Floor(available / remarkTagRowHeight) * remarkTagRowHeight);
            if (Math.Abs(remarkScroll.Height - height) > 0.5) remarkScroll.Height = height;
        }
        scroll.SizeChanged += (_, _) => FitRemarkTags();
        scroll.ScrollChanged += (_, e) =>
        {
            if (ReferenceEquals(e.OriginalSource, scroll)
                && (e.ViewportHeightChange != 0 || e.ExtentHeightChange != 0)) FitRemarkTags();
        };
        remarkScroll.IsVisibleChanged += (_, _) => FitRemarkTags();
        foreach (var field in stack.Children.OfType<FrameworkElement>().Where(field => field != remarkScroll))
            field.SizeChanged += (_, _) => FitRemarkTags();
        var footer = new Border
        {
            BorderBrush = line,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(12, 10, 12, 12),
            Child = new StackPanel { Children = { annotationError, actions } }
        };
        DockPanel.SetDock(footer, Dock.Bottom);
        var layout = new DockPanel { Children = { footer, scroll } };
        var side = new Border { BorderBrush = line, BorderThickness = new Thickness(1), CornerRadius = (CornerRadius)FindResource("PanelCornerRadius"), Child = layout };
        side.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
        return side;
    }

    private Border BuildAnnotationStatusCard(Brush line)
    {
        annotationPosition = new TextBlock
        {
            Text = "", FontSize = 11, FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(10, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed
        };
        annotationPosition.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
        System.Windows.Automation.AutomationProperties.SetName(annotationPosition, "图片位置");
        annotationContext = new TextBlock
        {
            Text = model.BatchSummary.Replace(" · 批次 ", " · ", StringComparison.Ordinal), FontSize = 11, FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis,
            ToolTip = model.BatchSummary,
            Visibility = model.BatchSummary.Length > 0 ? Visibility.Visible : Visibility.Collapsed
        };
        annotationContext.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
        System.Windows.Automation.AutomationProperties.SetName(annotationContext, "批次信息");

        annotationStatus = new System.Windows.Shapes.Path { Style = ThemeStyle("IconGlyph"),
            Width = 14, Height = 14, Stretch = Stretch.Uniform };
        annotationHistoryButton = new Button
        {
            Style = ThemeStyle("AnnotationHistoryButton"),
            IsEnabled = false
        };
        annotationHistoryChevron = new RotateTransform();
        var chevron = new System.Windows.Shapes.Path
        {
            Data = (Geometry)FindResource("IconChevronGeometry"),
            Style = ThemeStyle("IconGlyph"),
            Width = 10,
            Height = 6,
            UseLayoutRounding = false,
            Stretch = Stretch.Uniform,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 0, 0, 0),
            RenderTransform = annotationHistoryChevron,
            RenderTransformOrigin = new Point(0.5, 0.5)
        };
        chevron.SetBinding(VisibilityProperty, new Binding(nameof(IsEnabled))
        {
            Source = annotationHistoryButton,
            Converter = new BooleanToVisibilityConverter()
        });
        annotationHistoryButton.Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { annotationStatus, chevron } };
        annotationHistoryButton.Click += async (_, _) => await ToggleAnnotationHistoryAsync();
        var contextRow = new Grid();
        contextRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        contextRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        annotationContext.VerticalAlignment = VerticalAlignment.Center;
        annotationHistoryButton.VerticalAlignment = VerticalAlignment.Center;
        annotationHistoryButton.Margin = new Thickness(8, 0, 0, 0);
        contextRow.Children.Add(annotationContext);
        Grid.SetColumn(annotationHistoryButton, 1);
        contextRow.Children.Add(annotationHistoryButton);

        annotationImageName = new TextBlock
        {
            FontSize = 12, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap,
            LineHeight = 16, LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            Height = 32, TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 4, 0, 0)
        };
        annotationImageDate.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
        annotationImageDate.TextTrimming = TextTrimming.CharacterEllipsis;
        annotationHistory = new StackPanel
        {
            Margin = new Thickness(0, 6, 0, 0),
            Visibility = Visibility.Collapsed
        };
        System.Windows.Automation.AutomationProperties.SetName(annotationHistory, "标注历史");

        var metaRow = new Grid { Margin = new Thickness(0, 2, 0, 0) };
        metaRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        metaRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        metaRow.Children.Add(annotationImageDate);
        Grid.SetColumn(annotationPosition, 1);
        metaRow.Children.Add(annotationPosition);

        var card = new Border
        {
            Child = new StackPanel { Children = { contextRow, annotationImageName, metaRow, annotationHistory } },
            Margin = new Thickness(0, 8, 0, 0), Padding = new Thickness(10, 7, 10, 7),
            CornerRadius = (CornerRadius)FindResource("PanelCornerRadius"), BorderBrush = line, BorderThickness = new Thickness(1)
        };
        card.SetResourceReference(Border.BackgroundProperty, "HeaderBrush");
        return card;
    }

    private async Task ToggleAnnotationHistoryAsync()
    {
        if (annotationHistory is null) return;
        if (annotationHistory.Visibility == Visibility.Visible)
        {
            annotationHistory.Visibility = Visibility.Collapsed;
            annotationHistoryChevron!.Angle = 0;
            return;
        }
        if (showAnnotatedImages is not null && !await showAnnotatedImages()) return;
        if (disposed) return;
        var history = model.History;
        if (history.Count == 0) return;
        annotationHistory.Children.Clear();
        foreach (var record in history) annotationHistory.Children.Add(BuildHistoryRecord(record));
        annotationHistory.Visibility = Visibility.Visible;
        annotationHistoryChevron!.Angle = 180;
    }

    private Border BuildHistoryRecord(RemoteAnnotation record)
    {
        var fields = new Grid();
        fields.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(60) });
        fields.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        void AddField(string name, string? value)
        {
            int row = fields.RowDefinitions.Count;
            fields.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var label = FieldLabel(name, 0);
            var text = new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(value) ? "未记录" : value,
                TextWrapping = TextWrapping.Wrap,
                FontSize = 11,
                Margin = new Thickness(0, 0, 0, 3)
            };
            text.SetResourceReference(TextBlock.ForegroundProperty, "InkBrush");
            Grid.SetRow(label, row);
            Grid.SetRow(text, row);
            Grid.SetColumn(text, 1);
            fields.Children.Add(label);
            fields.Children.Add(text);
        }

        AddField("时间", AnnotationContext.GetDisplayTime(record.UpdatedAt)?.ToString("yyyy.MM.dd HH:mm:ss"));
        AddField("操作人", record.Operator);
        AddField("归类", record.CategoryName);
        AddField("处理方案", record.PlanName);
        if (!string.IsNullOrWhiteSpace(record.Note)) AddField("备注", record.Note);

        var item = new Border
        {
            Child = fields,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(0, 8, 0, 5)
        };
        item.SetResourceReference(Border.BorderBrushProperty, "HairlineBrush");
        return item;
    }

    private TextBlock FieldLabel(string text, double top)
    {
        var label = new TextBlock { Text = text, FontSize = 11, Margin = new Thickness(0, top, 0, 0) };
        label.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        return label;
    }

    private static void UpdatePickerLabel(TextBlock label, string value, string placeholder)
    {
        bool empty = string.IsNullOrWhiteSpace(value);
        label.Text = empty ? placeholder : value;
        label.SetResourceReference(TextBlock.ForegroundProperty, empty ? "MutedBrush" : "InkBrush");
    }

    // 用按钮 + 主题化菜单代替 ComboBox：暗色下原生 ComboBox 会露出浅色弹层。
    private (Button Button, TextBlock Label) CreatePicker(string placeholder)
    {
        var label = new TextBlock
        {
            Text = placeholder,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 0, 18, 0)
        };
        UpdatePickerLabel(label, "", placeholder);
        var chevron = new System.Windows.Shapes.Path
        {
            Data = (Geometry)FindResource("IconChevronGeometry"),
            Style = ThemeStyle("IconGlyph"),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };
        chevron.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "MutedBrush");
        var content = new Grid();
        content.Children.Add(label);
        content.Children.Add(chevron);
        var button = new Button
        {
            Content = content,
            Style = ThemeStyle("AnnotationFieldButton"),
            Padding = new Thickness(10, 0, 10, 0),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ToolTip = placeholder
        };
        button.Click += (_, _) => ShowPickerMenu(button);
        return (button, label);
    }

    private Grid CreatePickerRow(Button picker, TextBlock label, AnnotationDictionaryKind kind, string fieldName)
    {
        System.Windows.Automation.AutomationProperties.SetName(picker, fieldName);
        var row = new Grid { Margin = new Thickness(0, 6, 0, 0) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var add = new Button
        {
            Content = new System.Windows.Shapes.Path { Data = (Geometry)FindResource("IconAddGeometry"), Style = ThemeStyle("IconGlyph") },
            Style = ThemeStyle("AnnotationFieldButton"),
            Padding = new Thickness(0),
            Margin = new Thickness(6, 0, 0, 0),
            ToolTip = "新增" + fieldName
        };
        add.SetResourceReference(WidthProperty, "FormControlHeight");
        System.Windows.Automation.AutomationProperties.SetName(add, "新增" + fieldName);
        add.Click += (_, _) => ShowDictionaryEditor(picker, label, kind, fieldName);
        dictionaryEditors.Add(add);
        row.Children.Add(picker);
        Grid.SetColumn(add, 1);
        row.Children.Add(add);
        return row;
    }

    private void ShowDictionaryEditor(Button anchor, TextBlock? label, AnnotationDictionaryKind kind, string fieldName)
    {
        if (model.IsBusy || loadingDictionary) return;
        var input = new TextBox { MaxLength = AnnotationStore.NameLimit, Margin = new Thickness(0, 6, 0, 0), Style = ThemeStyle("AnnotationFieldInput") };
        System.Windows.Automation.AutomationProperties.SetName(input, fieldName + "名称");
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed };
        error.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");
        var save = new Button { Content = "保存", MinWidth = 64, Style = ThemeStyle("FormPrimaryButton") };
        var cancel = new Button { Content = "取消", MinWidth = 64, Margin = new Thickness(0, 0, 8, 0), Style = ThemeStyle("FormButton") };
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 10, 0, 0),
            Children = { cancel, save }
        };
        var editor = new StackPanel { Margin = new Thickness(8), Children = { FieldLabel("新增" + fieldName, 0), input, error, buttons } };
        var popup = CreateAnnotationPopup(anchor, editor);
        cancel.Click += (_, _) => popup.IsOpen = false;
        popup.Opened += (_, _) => input.Focus();
        editor.PreviewKeyDown += async (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; await SaveAsync(); }
            else if (e.Key == Key.Escape && !model.IsAddingDictionary) { e.Handled = true; popup.IsOpen = false; }
        };
        save.Click += async (_, _) => await SaveAsync();
        popup.IsOpen = true;

        async Task SaveAsync()
        {
            if (model.IsBusy) return;
            error.Visibility = Visibility.Collapsed;
            editor.IsEnabled = false;
            try
            {
                bool saved = await model.AddDictionaryItemAsync(kind, input.Text);
                if (disposed) return;
                if (saved)
                {
                    annotationHint!.Visibility = Visibility.Collapsed;
                    popup.IsOpen = false;
                    Toast.Show(Window.GetWindow(this), "字典已保存");
                }
                else
                {
                    error.Text = model.Error;
                    error.Visibility = Visibility.Visible;
                    input.Focus();
                }
            }
            finally { editor.IsEnabled = true; }
        }
    }

    private void RefreshRemarkTags()
    {
        remarkItems = model.Dictionary?.Remarks ?? [];
        bool hasRemarks = remarkItems.Length > 0;
        if (remarkFilter is not null)
        {
            if (!hasRemarks) remarkFilter.Clear();
            if (remarkFilterHost is not null)
                remarkFilterHost.Visibility = hasRemarks ? Visibility.Visible : Visibility.Collapsed;
        }
        if (remarkScroll is not null)
            remarkScroll.Visibility = hasRemarks ? Visibility.Visible : Visibility.Collapsed;
        RenderRemarkTags();
    }

    private void RenderRemarkTags()
    {
        if (remarkTags is null) return;
        remarkTags.Children.Clear();
        string query = remarkFilter?.Text.Trim() ?? "";
        var matches = remarkItems
            .Where(item => query.Length == 0 || item.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase))
            .ToArray();
        foreach (var item in matches)
        {
            var tag = new Button
            {
                Content = new TextBlock { Text = item.Name, TextTrimming = TextTrimming.CharacterEllipsis },
                Style = ThemeStyle("FormButton"), Height = 26, MinHeight = 26,
                Padding = new Thickness(6, 0, 6, 0), Margin = new Thickness(0, 6, 4, 0),
                MaxWidth = 220, ToolTip = "添加到备注：" + item.Name
            };
            System.Windows.Automation.AutomationProperties.SetName(tag, "备注标签：" + item.Name);
            tag.Click += (_, _) =>
            {
                if (model.AppendRemark(item.Name)) noteBox!.CaretIndex = model.Note.Length;
                else if (model.Error.Length > 0) Toast.Show(Window.GetWindow(this), model.Error, ToastKind.Danger);
            };
            remarkTags.Children.Add(tag);
        }
        if (matches.Length == 0 && remarkItems.Length > 0)
        {
            var empty = new TextBlock { Text = "没有匹配的标签", FontSize = 11, Margin = new Thickness(8, 6, 0, 0) };
            empty.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            remarkTags.Children.Add(empty);
        }
        remarkScroll?.ScrollToTop();
    }

    // 自绘下拉：弹出层里放搜索框和一列按钮，避开 ContextMenu/MenuItem 原生模板的勾选列白条。
    private void ShowPickerMenu(Button button)
    {
        if (model.IsBusy || loadingDictionary) return;
        var kind = ReferenceEquals(button, categoryPicker) ? AnnotationDictionaryKind.Category : AnnotationDictionaryKind.Plan;
        var items = kind == AnnotationDictionaryKind.Category ? model.Dictionary?.Categories : model.Dictionary?.Plans;
        if (items is null || items.Length == 0)
        {
            annotationHint!.Text = "服务端未配置标注字典，暂时无法选择。";
            annotationHint.Visibility = Visibility.Visible;
            return;
        }

        // 保持服务端字典顺序，避免下拉选项位置随使用记录变化。
        var ordered = items;

        var stack = new StackPanel();
        TextBox? search = null;
        var content = new DockPanel { LastChildFill = true };
        if (kind == AnnotationDictionaryKind.Category)
        {
            search = new TextBox
            {
                Height = 26, MinHeight = 0, FontSize = 11, Padding = new Thickness(22, 0, 6, 0),
                VerticalContentAlignment = VerticalAlignment.Center,
                Style = ThemeStyle("ToolbarTextInput"), ToolTip = "筛选异常归类"
            };
            System.Windows.Automation.AutomationProperties.SetName(search, "筛选异常归类");
            var searchIcon = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M10.5,6.5 A4,4 0 1 1 2.5,6.5 A4,4 0 1 1 10.5,6.5 M9.2,9.2 L12.5,12.5"),
                StrokeThickness = 1.2, Width = 12, Height = 12, Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(7, 0, 0, 0), IsHitTestVisible = false
            };
            searchIcon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "MutedBrush");
            var searchHost = new Grid
            {
                Height = 26, Margin = new Thickness(8, 8, 8, 6),
                VerticalAlignment = VerticalAlignment.Center
            };
            searchHost.Children.Add(search);
            searchHost.Children.Add(searchIcon);
            DockPanel.SetDock(searchHost, Dock.Top);
            content.Children.Add(searchHost);
            search.TextChanged += (_, _) => Rebuild();
        }

        var scroll = new ScrollViewer
        {
            Content = stack,
            MaxHeight = 280,
            Margin = new Thickness(0, 4, 0, 4),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        content.Children.Add(scroll);
        var popup = CreateAnnotationPopup(button, content);

        void Rebuild()
        {
            stack.Children.Clear();
            string query = search?.Text.Trim() ?? "";
            var matches = ordered
                .Where(item => query.Length == 0 || item.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase))
                .ToArray();
            var ghost = ThemeStyle("GhostButton");
            foreach (var item in matches)
            {
                var option = new Button
                {
                    Content = new TextBlock { Text = item.Name, TextTrimming = TextTrimming.CharacterEllipsis },
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    Padding = new Thickness(10, 5, 10, 5),
                    Margin = new Thickness(2, 1, 2, 1),
                    MinHeight = 28
                };
                if (ghost is not null) option.Style = ghost;
                option.Click += (_, _) =>
                {
                    if (ReferenceEquals(button, categoryPicker)) model.SelectCategory(item);
                    else model.Plan = item.Name;
                    if (pickerPopup is not null) pickerPopup.IsOpen = false;
                };
                stack.Children.Add(option);
            }
            if (matches.Length == 0)
            {
                var empty = new TextBlock { Text = "没有匹配的字典项", FontSize = 11, Margin = new Thickness(10, 8, 10, 8) };
                empty.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
                stack.Children.Add(empty);
            }
        }

        if (search is not null)
        {
            search.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    e.Handled = true;
                    stack.Children.OfType<Button>().FirstOrDefault()?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                else if (e.Key == Key.Escape)
                {
                    e.Handled = true;
                    popup.IsOpen = false;
                }
                else if (e.Key == Key.Down)
                {
                    var first = stack.Children.OfType<Button>().FirstOrDefault();
                    if (first is not null) { e.Handled = true; first.Focus(); }
                }
            };
        }
        content.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            popup.IsOpen = false;
        };
        popup.Opened += (_, _) =>
        {
            if (search is not null) search.Focus();
            else stack.Children.OfType<Button>().FirstOrDefault()?.Focus();
        };
        Rebuild();
        popup.IsOpen = true;
    }

    private Popup CreateAnnotationPopup(Button anchor, UIElement content)
    {
        if (pickerPopup is not null) pickerPopup.IsOpen = false;
        var border = new Border
        {
            Style = ThemeStyle("PopupSurface"),
            Child = content
        };
        var popup = new Popup
        {
            PlacementTarget = anchor,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
            StaysOpen = false,
            AllowsTransparency = true,
            Child = border,
            Width = Math.Max(anchor.ActualWidth, 280)
        };
        pickerPopup = popup;
        return popup;
    }

    private void UpdateCurrentAnnotationStatus()
    {
        string imageName = model.ImageName;
        var history = model.History;
        var latest = history.FirstOrDefault();
        bool annotated = latest is not null;
        bool batchAnnotated = model.BatchHasAnnotations;
        annotationImageName!.Text = imageName;
        string? historyError = model.HistoryReadError;
        string statusText = model.PendingWrite switch
        {
            AnnotationWriteKind.Submit when model.IsWriting => "正在提交…",
            AnnotationWriteKind.Edit when model.IsWriting => "正在保存修改…",
            AnnotationWriteKind.Revoke when model.IsWriting => "正在撤销…",
            _ when historyError is not null => "状态未知",
            _ => annotated ? $"已标注 {history.Count} 次" : batchAnnotated ? "本批已标注，当前图片未标注" : "未标注"
        };
        annotationStatus!.Data = (Geometry)FindResource(model.IsWriting ? "IconRetryAnnotationGeometry"
            : historyError is not null ? "IconAnnotationUnknownGeometry"
            : batchAnnotated ? "IconAnnotationDoneGeometry" : "IconAnnotationPendingGeometry");
        annotationStatus.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty,
            model.IsWriting ? "AccentBrush" : historyError is not null ? "DangerBrush" : batchAnnotated ? "SuccessBrush" : "AnnotationActionBrush");
        bool canBrowse = batchAnnotated && showAnnotatedImages is not null && historyError is null;
        annotationHistoryButton!.IsEnabled = !model.IsWriting && (annotated || canBrowse);
        annotationHistoryButton.ToolTip = historyError is not null ? statusText + "\n" + historyError
            : latest is not null ? $"{statusText}\n最近一次 · {latest.CategoryName} / {latest.PlanName}\n点击查看标注历史"
            : canBrowse ? statusText + "\n点击查看本批已标注图片" : statusText;
        ToolTipService.SetShowOnDisabled(annotationHistoryButton, true);
        System.Windows.Automation.AutomationProperties.SetName(annotationHistoryButton,
            annotated ? $"{statusText}，查看标注历史" : canBrowse ? $"{statusText}，查看已标注图片" : statusText);
        annotationHistory!.Visibility = Visibility.Collapsed;
        annotationHistory.Children.Clear();
        annotationHistoryChevron!.Angle = 0;
        submitButton!.Content = annotated ? "修改标注" : "提交标注";
        revokeButton!.Visibility = annotated ? Visibility.Visible : Visibility.Collapsed;
    }

}
