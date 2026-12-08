using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RemoteFiles.Desktop;
using Transfer.Core.Remote;
using Transfer.Desktop;

namespace RemoteFiles.Client;

public partial class AnnotationReportWindow : Window
{
    private const string AllChoices = "全部";
    private readonly AnnotationReportViewModel model;
    private (TextBox Text, object Row, object? PreviousRow)? textPress;

    public AnnotationReportWindow(RemoteFileClient client) : this(ClientServices.CreateReportModel(client)) { }
    public AnnotationReportWindow(AnnotationReportViewModel model)
    {
        this.model = model;
        InitializeComponent();
        DataContext = model;
        ReportGrid.PreviewMouseLeftButtonDown += (_, _) => textPress = null;
        ReportGrid.AddHandler(MouseLeftButtonDownEvent, new MouseButtonEventHandler(RestoreRowDuringTextPress), true);
        ReportGrid.AddHandler(Mouse.MouseUpEvent, new MouseButtonEventHandler(CompleteTextPress), true);
        ThemeLoader.Apply(this);
        ThemeManager.SetMatchCaptionToCanvas(this, true);
        ResetFilters();
        PageSize.ItemsSource = new[] { 20, 50, 100 };
        PageSize.SelectedItem = model.PageSize;
        model.PropertyChanged += Model_PropertyChanged;
        Model_PropertyChanged(model, new(null));
        Loaded += LoadOnce;
        Closed += (_, _) => { model.PropertyChanged -= Model_PropertyChanged; model.Dispose(); };
    }

    private async void LoadOnce(object sender, RoutedEventArgs e)
    {
        Loaded -= LoadOnce;
        await Task.WhenAll(RefreshAsync(), model.LoadCategoriesAsync());
    }
    private Task RefreshAsync() => model.RefreshAsync(new(StartDate.SelectedDate, EndDate.SelectedDate,
        DeviceFilter.Text, ReadChoice(TypeFilter), BatchFilter.Text, ReadChoice(OperatorFilter), ReadChoice(CategoryFilter)));
    private async void Query_Click(object sender, RoutedEventArgs e) => await RefreshAsync();
    private async void Reset_Click(object sender, RoutedEventArgs e) { ResetFilters(); await RefreshAsync(); }

    private void ResetFilters()
    {
        var today = DateTime.Today;
        StartDate.DisplayDateEnd = EndDate.DisplayDateEnd = today;
        StartDate.SelectedDate = EndDate.SelectedDate = today.AddDays(-1);
        DeviceFilter.Clear(); BatchFilter.Clear();
        TypeFilter.ItemsSource ??= new[] { AllChoices, AnnotationReportQuery.Equipment616 };
        foreach (var filter in new[] { TypeFilter, OperatorFilter, CategoryFilter })
        {
            filter.ItemsSource ??= new[] { AllChoices };
            filter.SelectedItem = AllChoices;
        }
    }

    private void Model_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        bool Has(string name) => e.PropertyName is null || e.PropertyName == name;
        if (Has(nameof(model.Status))) ReportStatus.Text = model.Status;
        if (Has(nameof(model.IsLoading))) SetQueryLoading(model.IsLoading);
        if (Has(nameof(model.CanCancel))) CancelQuery.IsEnabled = model.CanCancel;
        if (Has(nameof(model.PageRows))) RenderPage();
        if (Has(nameof(model.TypeChoices))) AddChoices(TypeFilter, model.TypeChoices);
        if (Has(nameof(model.OperatorChoices))) AddChoices(OperatorFilter, model.OperatorChoices);
        if (Has(nameof(model.CategoryChoices))) AddChoices(CategoryFilter, model.CategoryChoices);
        if (Has(nameof(model.Statistics))) EquipmentStatistics.ItemsSource = model.Statistics;
        if (Has(nameof(model.StatisticsStatus))) StatisticsStatus.Text = model.StatisticsStatus;
        if (Has(nameof(model.StatisticsLabel))) StatisticsDate.Text = model.StatisticsLabel;
        if (Has(nameof(model.SortMember)))
            foreach (var column in ReportGrid.Columns)
                column.SortDirection = column.SortMemberPath == model.SortMember ? model.SortDirection : null;
    }

    private void SetQueryLoading(bool loading)
    {
        Filters.IsEnabled = Pager.IsEnabled = !loading;
        LoadProgress.Visibility = CancelQuery.Visibility = loading ? Visibility.Visible : Visibility.Collapsed;
        LoadProgress.IsIndeterminate = loading;
        if (loading) LoadProgress.Value = 0;
    }
    private void CancelQuery_Click(object sender, RoutedEventArgs e) => model.Cancel();

    private void ReportText_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is TextBox { DataContext: RemoteAnnotation row } text)
            textPress = (text, row, ReportGrid.SelectedItem);
    }
    private void RestoreRowDuringTextPress(object sender, MouseButtonEventArgs e)
    {
        // DataGrid selects the pressed cell's row before the mouse event bubbles back here.
        if (textPress is { } press && ReportGrid.SelectedItem != press.PreviousRow)
            ReportGrid.SelectedItem = press.PreviousRow;
    }
    private void CompleteTextPress(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || textPress is not { } press) return;
        textPress = null;
        if (press.Text.DataContext != press.Row || press.Text.SelectionLength != 0) return;
        ReportGrid.SelectedItem = press.Row;
        ReportGrid.Focus();
    }

    private void RenderPage()
    {
        textPress = null;
        ReportGrid.ItemsSource = model.PageRows;
        if (model.PageRows.Length > 0) ReportGrid.ScrollIntoView(model.PageRows[0]);
        PageStatus.Text = $"{(model.PageCount == 0 ? 0 : model.PageIndex + 1)} / {model.PageCount}";
        FirstPageButton.IsEnabled = PreviousPageButton.IsEnabled = model.PageIndex > 0;
        NextPageButton.IsEnabled = LastPageButton.IsEnabled = model.PageIndex + 1 < model.PageCount;
    }
    private void PageSize_Changed(object sender, SelectionChangedEventArgs e)
    { if (PageSize.SelectedItem is int size) model.PageSize = size; }
    private void FirstPage_Click(object sender, RoutedEventArgs e) => model.SetPage(0);
    private void PreviousPage_Click(object sender, RoutedEventArgs e) => model.SetPage(model.PageIndex - 1);
    private void NextPage_Click(object sender, RoutedEventArgs e) => model.SetPage(model.PageIndex + 1);
    private void LastPage_Click(object sender, RoutedEventArgs e) => model.SetPage(model.PageCount - 1);
    private void ReportGrid_Sorting(object sender, DataGridSortingEventArgs e)
    {
        e.Handled = true;
        if (model.IsLoading || string.IsNullOrEmpty(e.Column.SortMemberPath)) return;
        var direction = e.Column.SortDirection == ListSortDirection.Ascending ? ListSortDirection.Descending : ListSortDirection.Ascending;
        model.Sort(e.Column.SortMemberPath, direction);
    }
    private static string ReadChoice(ComboBox filter) => filter.SelectedItem is string text && text != AllChoices ? text.Trim() : "";
    private static void AddChoices(ComboBox filter, IEnumerable<string> values)
    {
        string selected = filter.SelectedItem as string ?? AllChoices;
        filter.ItemsSource = new[] { AllChoices }.Concat(values).ToArray();
        filter.SelectedItem = selected;
    }
}
