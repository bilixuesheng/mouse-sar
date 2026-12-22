using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace MouseSar.App;

/// <summary>One setting, as in the settings of Windows: an icon, what it is and what it does, and its control at the right.</summary>
public sealed partial class SettingRow : ContentControl
{
    public static readonly DependencyProperty GlyphProperty = Text(nameof(Glyph));
    public static readonly DependencyProperty TitleProperty = Text(nameof(Title));
    public static readonly DependencyProperty DescriptionProperty = Text(nameof(Description));

    public string Glyph { get => (string)GetValue(GlyphProperty); set => SetValue(GlyphProperty, value); }
    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string Description { get => (string)GetValue(DescriptionProperty); set => SetValue(DescriptionProperty, value); }

    /// <summary>A screen reader says the title for the control.</summary>
    protected override void OnContentChanged(object oldContent, object newContent)
    {
        base.OnContentChanged(oldContent, newContent);
        if (newContent is Control control) AutomationProperties.SetName(control, Title);
    }

    private static DependencyProperty Text(string name) =>
        DependencyProperty.Register(name, typeof(string), typeof(SettingRow), new PropertyMetadata(""));
}
