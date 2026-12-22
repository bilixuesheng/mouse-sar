using System.Numerics;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Windows.UI.ViewManagement;

namespace MouseSar.App;

/// <summary>The bar at the side and the page it has chosen, and the title bar over both.</summary>
public sealed partial class MainWindow
{
    private (ListViewItem Item, FontIcon Icon, UIElement Page)[] Pages =>
    [
        (HomeItem, HomeIcon, HomePage),
        (TransferItem, TransferIcon, TransferPage),
        (ControlItem, ControlIcon, ControlPage),
        (UpdateItem, UpdateIcon, UpdatePage),
        (SettingsItem, SettingsIcon, SettingsPage),
    ];

    private void InitPages()
    {
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TopBar);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        if (new UISettings().AnimationsEnabled) LetPagesRise();
        TopItems.SelectedItem = HomeItem;
    }

    /// <summary>Each page comes up a little as it appears.</summary>
    private void LetPagesRise()
    {
        var fade = Compositor.CreateScalarKeyFrameAnimation();
        fade.Target = "Opacity";
        fade.InsertKeyFrame(0, 0);
        fade.InsertKeyFrame(1, 1);
        fade.Duration = TimeSpan.FromMilliseconds(150);
        var rise = Compositor.CreateVector3KeyFrameAnimation();
        rise.Target = "Translation";
        rise.InsertKeyFrame(0, new Vector3(0, 28, 0));
        rise.InsertKeyFrame(1, Vector3.Zero, Compositor.CreateCubicBezierEasingFunction(new Vector2(0.1f, 0.9f), new Vector2(0.2f, 1)));
        rise.Duration = TimeSpan.FromMilliseconds(350);
        var both = Compositor.CreateAnimationGroup();
        both.Add(fade);
        both.Add(rise);
        foreach (var (_, _, page) in Pages)
        {
            ElementCompositionPreview.SetIsTranslationEnabled(page, true);
            ElementCompositionPreview.SetImplicitShowAnimation(page, both);
        }
    }

    private void OnPageChosen(object sender, SelectionChangedEventArgs e)
    {
        if (e.AddedItems.FirstOrDefault() is not ListViewItem chosen) return;
        (ReferenceEquals(sender, TopItems) ? BottomItems : TopItems).SelectedItem = null;
        foreach (var (item, icon, page) in Pages)
        {
            icon.Style = (Style)Root.Resources[item == chosen ? "ChosenBarIcon" : "BarIcon"];
            page.Visibility = item == chosen ? Visibility.Visible : Visibility.Collapsed;
        }
        Scroller.ChangeView(null, 0, null, disableAnimation: true);
        ShowNotice(); // what was said on the page before is done with
    }

    /// <summary>Says this under the page, whichever it is; nothing for "".</summary>
    private void Say(string text)
    {
        SettingsHint.Text = text;
        HintBar.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }
}
