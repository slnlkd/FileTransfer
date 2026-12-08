using System.IO;
using System.Windows;
using System.Windows.Controls;
using RemoteFiles.Desktop;
using Transfer.Desktop;

namespace RemoteFiles.Client;

internal sealed class NewReleaseVersionWindow : Window
{
    internal string? SelectedVersion { get; private set; }

    internal NewReleaseVersionWindow(Window owner, string suggested)
    {
        Owner = owner;
        Icon = owner.Icon;
        Title = "创建新版本";
        Width = 370;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        ThemeLoader.Apply(this);
        ThemeManager.SetMatchCaptionToCanvas(this, true);
        SetResourceReference(BackgroundProperty, "CanvasBrush");
        SetResourceReference(ForegroundProperty, "InkBrush");
        SetResourceReference(FontFamilyProperty, "UiFontFamily");
        FontSize = 12;
        var panel = new StackPanel { Margin = new Thickness(12) };
        var input = new TextBox { Text = suggested, Style = (Style)FindResource("ToolbarTextInput") };
        panel.Children.Add(new Label { Content = "新版本号", Target = input, Padding = new Thickness(0, 0, 0, 5) });
        panel.Children.Add(input);
        var error = new TextBlock { Text = "可输入 2.2，自动规范为 2.2.0", Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };
        error.SetResourceReference(ForegroundProperty, "MutedBrush");
        panel.Children.Add(error);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        var cancel = new Button { Content = "取消", IsCancel = true, Style = (Style)FindResource("FormButton"), Margin = new Thickness(0, 0, 6, 0) };
        var create = new Button { Content = "创建", IsDefault = true, Style = (Style)FindResource("FormPrimaryButton") };
        create.Click += (_, _) =>
        {
            try
            {
                string version = LocalReleaseBuilder.NormalizeVersion(input.Text);
                if (Version.Parse(version) < Version.Parse(suggested)) throw new IOException($"请输入 {suggested} 或更高的版本号。");
                SelectedVersion = version;
                DialogResult = true;
            }
            catch (IOException ex) { error.Text = ex.Message; }
        };
        actions.Children.Add(cancel);
        actions.Children.Add(create);
        panel.Children.Add(actions);
        Content = panel;
        Loaded += (_, _) => { input.Focus(); input.SelectAll(); };
    }
}
