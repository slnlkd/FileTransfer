using System.Windows;
using System.Windows.Controls;

namespace RemoteFiles.Client;

public sealed class AnnotationReportTextColumn : DataGridTextColumn
{
    protected override FrameworkElement GenerateElement(DataGridCell cell, object dataItem)
    {
        var text = new TextBox { IsReadOnly = true, Style = ElementStyle };
        text.SetBinding(TextBox.TextProperty, Binding);
        return text;
    }
}
