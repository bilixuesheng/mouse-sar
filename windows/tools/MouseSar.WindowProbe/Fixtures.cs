using System.Globalization;
using Forms = System.Windows.Forms;
using Wpf = System.Windows;
using WpfControls = System.Windows.Controls;

namespace MouseSar.WindowProbe;

/// <summary>
/// Small programs to control, each in a process of its own. A few times a second they write what happened to them, and
/// where their controls are, to a file: one "name=value" per line.
/// </summary>
internal static class Fixtures
{
    public static string StatePath(string name) => Path.Combine(Path.GetTempPath(), $"mousesar-probe-{name}.txt");

    public static Dictionary<string, string> State(string name)
    {
        for (var tries = 0; ; tries++)
        {
            try { return File.ReadAllLines(StatePath(name)).Select(l => l.Split('=', 2)).Where(p => p.Length == 2).ToDictionary(p => p[0], p => p[1]); }
            catch (IOException) when (tries < 20) { Thread.Sleep(50); }
        }
    }

    private static void Write(string name, params (string Key, object Value)[] state)
    {
        try { File.WriteAllLines(StatePath(name), state.Select(s => string.Create(CultureInfo.InvariantCulture, $"{s.Key}={s.Value}"))); }
        catch (IOException) { /* being read: next time */ }
    }

    public static void RunForms()
    {
        Forms.Application.EnableVisualStyles();
        var form = new Forms.Form { Text = "探针 WinForms", Left = 60, Top = 60, Width = 520, Height = 420, StartPosition = Forms.FormStartPosition.Manual };
        var button = new Forms.Button { Text = "点我", Left = 20, Top = 40, Width = 120, Height = 40 };
        var check = new Forms.CheckBox { Text = "选我", Left = 160, Top = 45, Width = 100, Height = 30 };
        var text = new Forms.TextBox { Left = 20, Top = 100, Width = 300 };
        // Browsers stop now and then for a second or more; this does when asked to.
        text.KeyDown += (_, e) => { if (e.KeyCode == Forms.Keys.F9) Thread.Sleep(1500); };
        var list = new Forms.ListBox { Left = 20, Top = 140, Width = 300, Height = 180 };
        for (var i = 0; i < 200; i++) list.Items.Add($"第 {i} 行");
        var panel = new Forms.Panel { Left = 340, Top = 100, Width = 140, Height = 220, BackColor = System.Drawing.Color.SteelBlue };
        var (clicks, drags, dialogs) = (0, 0, 0);
        button.Click += (_, _) => clicks++;
        panel.MouseMove += (_, e) => { if (e.Button == Forms.MouseButtons.Left) drags++; };
        var ask = new Forms.Button { Text = "对话框", Left = 270, Top = 40, Width = 100, Height = 40 };
        ask.Click += (_, _) =>
        {
            using var dialog = new Forms.Form { Text = "对话框", Width = 260, Height = 160, StartPosition = Forms.FormStartPosition.CenterParent };
            var ok = new Forms.Button { Text = "好", Left = 60, Top = 40, Width = 120, Height = 40, DialogResult = Forms.DialogResult.OK };
            dialog.Controls.Add(ok);
            dialog.Shown += (_, _) => _dialogButton = Centre(ok);
            if (dialog.ShowDialog(form) == Forms.DialogResult.OK) dialogs++;
            _dialogButton = "";
        };
        form.Controls.AddRange([button, check, text, list, panel, ask]);
        var menu = new Forms.MenuStrip();
        form.Controls.Add(menu);
        var timer = new Forms.Timer { Interval = 100, Enabled = true };
        timer.Tick += (_, _) => Write("forms",
            ("clicks", clicks), ("checked", check.Checked), ("text", text.Text), ("selected", text.SelectionLength), ("top", list.TopIndex),
            ("picked", list.SelectedIndex), ("drags", drags), ("dialogs", dialogs), ("dialogButton", _dialogButton),
            ("button", Centre(button)), ("check", Centre(check)), ("textBox", Centre(text)), ("textLeft", text.PointToScreen(default).X), ("list", Centre(list)), ("panel", Centre(panel)), ("ask", Centre(ask)));
        Forms.Application.Run(form);
    }

    /// <summary>Covers the whole screen and has the keyboard, like the program the person at the PC is using.</summary>
    public static void RunCover() => Forms.Application.Run(Cover("正在用的程序"));

    public static Forms.Form Cover(string title)
    {
        var form = new Forms.Form
        {
            Text = title, FormBorderStyle = Forms.FormBorderStyle.None, BackColor = System.Drawing.Color.FromArgb(240, 240, 235),
            WindowState = Forms.FormWindowState.Maximized,
        };
        form.Shown += (_, _) => form.Activate();
        return form;
    }

    private static string _dialogButton = "";

    private static string Centre(Forms.Control control)
    {
        var at = control.PointToScreen(new System.Drawing.Point(control.Width / 2, control.Height / 2));
        return $"{at.X},{at.Y}";
    }

    public static void RunWpf()
    {
        var app = new Wpf.Application();
        var window = new Wpf.Window { Title = "探针 WPF", Left = 90, Top = 90, Width = 520, Height = 420 };
        var button = new WpfControls.Button { Content = "点我", Height = 40 };
        var check = new WpfControls.CheckBox { Content = "选我", Height = 24 };
        var text = new WpfControls.TextBox { Height = 28 };
        var list = new WpfControls.ListBox { Height = 180 };
        for (var i = 0; i < 200; i++) list.Items.Add($"第 {i} 行");
        var panel = new WpfControls.StackPanel { Margin = new Wpf.Thickness(16) };
        foreach (var child in new Wpf.UIElement[] { button, check, text, list }) panel.Children.Add(child);
        window.Content = panel;
        var clicks = 0;
        button.Click += (_, _) => clicks++;
        var timer = new Wpf.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        timer.Tick += (_, _) => Write("wpf",
            ("clicks", clicks), ("checked", check.IsChecked == true), ("text", text.Text), ("top", Offset(list)), ("picked", list.SelectedIndex),
            ("button", Centre(button)), ("check", Centre(check, 20)), ("textBox", Centre(text)), ("list", Centre(list)));
        timer.Start();
        app.Run(window);

        static double Offset(WpfControls.ListBox list) =>
            Wpf.Media.VisualTreeHelper.GetChildrenCount(list) > 0 && Wpf.Media.VisualTreeHelper.GetChild(list, 0) is WpfControls.Border { Child: WpfControls.ScrollViewer s } ? s.VerticalOffset : -1;
    }

    private static string Centre(Wpf.FrameworkElement element, double? x = null)
    {
        var at = element.PointToScreen(new Wpf.Point(x ?? element.ActualWidth / 2, element.ActualHeight / 2));
        return $"{(int)at.X},{(int)at.Y}";
    }

    /// <summary>
    /// A page that shows in its title what happened to it: the upper half counts clicks, then comes a part that scrolls
    /// and changes with every picture drawn, and at the bottom one that takes text.
    /// </summary>
    public const string Page = """
        <!doctype html><meta charset=utf-8><title>probe page</title>
        <style>body{margin:0;height:100vh;display:flex;flex-direction:column}button{height:50%}#s{height:22%;overflow:auto}#s div{height:4000px;font-size:30px;background:linear-gradient(red,blue)}textarea{height:28%;box-sizing:border-box}button,textarea{font-size:30px}</style>
        <button id=b>click</button><div id=s><div id=d></div></div><textarea id=t></textarea>
        <script>
        let n=0,f=0,k='';
        const show=()=>document.title=`probe page clicks=${n} text=${t.value} end top=${Math.round(s.scrollTop)} height=${innerHeight} frames=${f} keys=${k} `;
        b.onclick=()=>{n++;show()};t.oninput=show;t.onkeydown=e=>{k=k.slice(-30)+(e.ctrlKey?'^':'')+e.key.replace(' ','_');show()};s.onscroll=show;setInterval(show,200);
        const draw=()=>{f++;d.textContent=f;requestAnimationFrame(draw)};draw();show()
        </script>
        """;
}
