using System.Windows;
using System.Windows.Controls;
using RemoteFiles.Desktop;
using Transfer.Core.Remote;
using Transfer.Desktop;

namespace RemoteFiles.Client;

internal sealed class UpdateConfirmationWindow : Window
{
    public UpdateConfirmationWindow(Window owner, RemoteUpdateInfo info, Version current)
    {
        Owner = owner;
        Icon = owner.Icon;
        Title = "检查更新";
        Width = Math.Min(480, SystemParameters.WorkArea.Width - 24);
        Height = Math.Min(420, SystemParameters.WorkArea.Height - 24);
        SizeToContent = SizeToContent.Manual;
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
        NameScope.SetNameScope(this, new NameScope());

        var layout = new Grid { Margin = new Thickness(14) };
        foreach (var height in new[] { GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto })
            layout.RowDefinitions.Add(new RowDefinition { Height = height });
        var summary = new StackPanel();
        summary.Children.Add(new TextBlock { Text = $"发现新版本 v{info.Version}", FontWeight = FontWeights.SemiBold });
        var version = new TextBlock { Text = $"当前版本 v{current.ToString(3)}", Margin = new Thickness(0, 4, 0, 0) };
        version.SetResourceReference(ForegroundProperty, "MutedBrush");
        summary.Children.Add(version);
        layout.Children.Add(summary);
        var label = new TextBlock { Text = "更新说明", Margin = new Thickness(0, 12, 0, 6) };
        Grid.SetRow(label, 1); layout.Children.Add(label);
        var notes = new TextBox
        {
            Name = "ReleaseNotes", Text = string.IsNullOrWhiteSpace(info.Notes) ? "本次更新未提供说明。" : info.Notes,
            IsReadOnly = true, IsUndoEnabled = false, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Height = double.NaN, VerticalAlignment = VerticalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Top, Padding = new Thickness(8)
        };
        notes.SetResourceReference(StyleProperty, "RoundedTextInput");
        RegisterName(notes.Name, notes);
        Grid.SetRow(notes, 2); layout.Children.Add(notes);
        var hint = new TextBlock { Text = "更新完成后客户端会自动重启。", Margin = new Thickness(0, 10, 0, 0) };
        hint.SetResourceReference(ForegroundProperty, "MutedBrush");
        Grid.SetRow(hint, 3); layout.Children.Add(hint);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        var cancel = Button("取消", "FormButton");
        cancel.IsCancel = true; cancel.Margin = new Thickness(0, 0, 6, 0);
        actions.Children.Add(cancel);
        var accept = Button("立即更新", "FormPrimaryButton");
        accept.Name = "ConfirmUpdate"; accept.IsDefault = true;
        accept.Click += (_, _) => DialogResult = true;
        RegisterName(accept.Name, accept);
        actions.Children.Add(accept);
        Grid.SetRow(actions, 4); layout.Children.Add(actions);
        Content = layout;
    }

    private static Button Button(string text, string style)
    {
        var button = new Button { Content = text, MinWidth = 64, Padding = new Thickness(12, 0, 12, 0) };
        button.SetResourceReference(StyleProperty, style);
        button.SetResourceReference(HeightProperty, "ToolbarControlHeight");
        return button;
    }
}
