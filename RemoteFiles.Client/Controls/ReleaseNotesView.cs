using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace RemoteFiles.Client;

/// <summary>发布与升级共用的只读说明；纯文本仍可完整选择和复制。</summary>
public sealed class ReleaseNotesView : RichTextBox
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string),
        typeof(ReleaseNotesView), new PropertyMetadata("", (owner, _) => ((ReleaseNotesView)owner).Render()));
    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }

    public ReleaseNotesView()
    {
        IsReadOnly = true;
        IsUndoEnabled = false;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        Padding = new Thickness(8, 6, 8, 6);
        BorderThickness = new Thickness(1);
        SetResourceReference(BackgroundProperty, "SurfaceBrush");
        SetResourceReference(BorderBrushProperty, "LineBrush");
        SetResourceReference(ForegroundProperty, "MutedBrush");
        SetResourceReference(FontFamilyProperty, "UiFontFamily");
        Render();
    }

    private void Render()
    {
        var document = new FlowDocument { PagePadding = new Thickness(0), FontSize = 12, LineHeight = 18 };
        document.SetResourceReference(TextElement.ForegroundProperty, "MutedBrush");
        document.SetResourceReference(TextElement.FontFamilyProperty, "UiFontFamily");
        foreach (var line in ReleaseNotesFormatting.Parse(Text))
        {
            var paragraph = new Paragraph { Margin = new Thickness(0, 0, 0, 4) };
            foreach (var part in line)
            {
                var run = new Run(part.Text);
                if (part.Bold)
                {
                    run.FontWeight = FontWeights.SemiBold;
                    run.SetResourceReference(TextElement.ForegroundProperty, "InkBrush");
                }
                paragraph.Inlines.Add(run);
            }
            document.Blocks.Add(paragraph);
        }
        Document = document;
    }
}
