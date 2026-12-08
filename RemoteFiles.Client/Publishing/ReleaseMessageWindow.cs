using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RemoteFiles.Desktop;
using Transfer.Desktop;

namespace RemoteFiles.Client;

internal sealed class ReleaseMessageWindow : Window
{
    internal ReleaseMessageWindow(Window owner, string title, string version, string server, bool confirm)
    {
        Owner = owner;
        Icon = owner.Icon;
        Title = title;
        Width = 370;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        UseLayoutRounding = true;
        ThemeLoader.Apply(this);
        ThemeManager.SetMatchCaptionToCanvas(this, true);
        SetResourceReference(BackgroundProperty, "CanvasBrush");
        SetResourceReference(ForegroundProperty, "InkBrush");
        SetResourceReference(FontFamilyProperty, "UiFontFamily");
        FontSize = 12;

        var content = new StackPanel { Margin = new Thickness(12) };
        content.Children.Add(new TextBlock { Text = $"客户端 {version}", FontWeight = FontWeights.SemiBold });
        var target = new TextBlock { Text = server, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };
        target.SetResourceReference(ForegroundProperty, "MutedBrush");
        content.Children.Add(target);
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 14, 0, 0)
        };
        if (confirm)
        {
            var cancel = CreateButton("取消", "FormButton");
            cancel.Margin = new Thickness(0, 0, 6, 0);
            cancel.IsCancel = true;
            actions.Children.Add(cancel);
        }
        var accept = CreateButton("确定", "FormPrimaryButton");
        accept.IsDefault = true;
        accept.Click += (_, _) => DialogResult = true;
        actions.Children.Add(accept);
        content.Children.Add(actions);
        Content = content;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            DialogResult = false;
            e.Handled = true;
        };
    }

    private Button CreateButton(string text, string style)
    {
        var button = new Button { Content = text, MinWidth = 54, Padding = new Thickness(10, 0, 10, 0) };
        button.SetResourceReference(StyleProperty, style);
        button.SetResourceReference(HeightProperty, "ToolbarControlHeight");
        return button;
    }
}
