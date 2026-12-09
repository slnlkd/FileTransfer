using System.Windows;

namespace RemoteFiles.Desktop;

internal static class ToolbarDatePicker
{
    public static readonly DependencyProperty IsTextEditableProperty = DependencyProperty.RegisterAttached(
        "IsTextEditable", typeof(bool), typeof(ToolbarDatePicker), new PropertyMetadata(false));

    public static bool GetIsTextEditable(DependencyObject target) => (bool)target.GetValue(IsTextEditableProperty);

    public static void SetIsTextEditable(DependencyObject target, bool value) => target.SetValue(IsTextEditableProperty, value);
}
