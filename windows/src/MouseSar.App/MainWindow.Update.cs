using System.Diagnostics;
using Microsoft.UI.Xaml;
using MouseSar.Core.Update;

namespace MouseSar.App;

/// <summary>应用内更新: check when the window opens, then one press swaps the files that have changed.</summary>
public sealed partial class MainWindow
{
    /// <summary>The window may be opened often, and Mouse SAR run for weeks.</summary>
    private static readonly TimeSpan CheckAgainAfter = TimeSpan.FromHours(1);

    private Release? _availableUpdate;
    private string _updateProblem = "";
    private DateTimeOffset _updateCheckedAt;
    private bool _updateBusy;

    private static AppVersion CurrentVersion => AppVersion.From(typeof(MainWindow).Assembly.GetName().Version!);

    private Updater NewUpdater() => new(new HttpUpdateTransport(), Settings.UpdateMirrors);

    private void InitUpdate()
    {
        MirrorsBox.Text = string.Join("\r", Settings.UpdateMirrors ?? Updater.BuiltInMirrors);
        UpdateText.Text = $"当前版本 {CurrentVersion}";
    }

    /// <summary>What the user sees when an update has started Mouse SAR again.</summary>
    public void ShowUpdated()
    {
        BottomItems.SelectedItem = UpdateItem;
        var stage = Path.Combine(AppContext.BaseDirectory, Updater.StageFolder);
        var problem = Path.Combine(stage, "problem.txt");
        if (File.Exists(problem)) _updateProblem = $"更新失败，还是原来的 {CurrentVersion}：{File.ReadAllText(problem)}\n";
        UpdateText.Text = _updateProblem.Length > 0 ? _updateProblem.TrimEnd() : $"已更新到 {CurrentVersion}。";
        Task.Run(() =>
        {
            try { Directory.Delete(stage, recursive: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* the next update does it */ }
        });
    }

    private void CheckForUpdateNowAndThen()
    {
        if (DateTimeOffset.Now - _updateCheckedAt > CheckAgainAfter) _ = CheckForUpdateAsync(quiet: true);
    }

    private async void OnUpdateClicked(object sender, RoutedEventArgs e)
    {
        if (_availableUpdate is null) await CheckForUpdateAsync(quiet: false);
        else await UpdateAsync(_availableUpdate);
    }

    private async Task CheckForUpdateAsync(bool quiet)
    {
        if (_updateBusy) return;
        _updateBusy = true;
        UpdateButton.IsEnabled = false;
        if (!quiet) UpdateText.Text = "正在检查更新…";
        _updateCheckedAt = DateTimeOffset.Now;
        try
        {
            _availableUpdate = await NewUpdater().CheckForUpdateAsync(CurrentVersion);
            UpdateDot.Visibility = _availableUpdate is null ? Visibility.Collapsed : Visibility.Visible;
            if (_availableUpdate is not null)
            {
                UpdateText.Text = $"{_updateProblem}发现新版本 {_availableUpdate.Version}（当前 {CurrentVersion}）。下载好后 Mouse SAR 会自己重新打开。";
                UpdateButton.Content = $"更新到 {_availableUpdate.Version}";
            }
            else if (!quiet)
            {
                UpdateText.Text = $"已是最新版本（{CurrentVersion}）。";
            }
        }
        catch (Exception ex)
        {
            if (!quiet) UpdateText.Text = $"检查更新失败：{ex.Message}";
        }
        finally
        {
            _updateBusy = false;
            UpdateButton.IsEnabled = true;
        }
    }

    private async Task UpdateAsync(Release release)
    {
        _updateBusy = true;
        UpdateButton.IsEnabled = false;
        _updateProblem = "";
        UpdateText.Text = "正在给 GitHub 和镜像测速…";
        UpdateProgress.IsIndeterminate = true;
        UpdateProgress.Visibility = Visibility.Visible;
        var progress = new Progress<DownloadProgress>(now =>
        {
            UpdateProgress.IsIndeterminate = now.Size is not > 0;
            if (now.Size is > 0) UpdateProgress.Value = (double)now.Done / now.Size.Value;
            UpdateText.Text = $"正在下载 {release.Version}：{Size(now.Done)}{(now.Size is > 0 ? $" / {Size(now.Size.Value)}" : "")}";
        });
        try
        {
            var (updater, program) = (NewUpdater(), AppContext.BaseDirectory);
            var stage = Path.Combine(program, Updater.StageFolder);
            await Task.Run(() => updater.StageAsync(release, program, progress));
            UpdateText.Text = "下载好了，正在重新打开…";
            var swap = Path.Combine(stage, Updater.SwapProgram);
            File.Copy(Path.Combine(program, Updater.SwapProgram), swap);
            Process.Start(new ProcessStartInfo(swap, [Environment.ProcessId.ToString()]) { UseShellExecute = false });
            _exit();
        }
        catch (Exception ex)
        {
            UpdateText.Text = $"更新失败：{ex.Message}";
            UpdateButton.IsEnabled = true;
        }
        finally
        {
            _updateBusy = false;
            UpdateProgress.Visibility = Visibility.Collapsed;
        }
    }

    private void OnSaveMirrorsClicked(object sender, RoutedEventArgs e)
    {
        var mirrors = MirrorsBox.Text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();
        var invalid = mirrors.FirstOrDefault(m => !Uri.TryCreate(m, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps);
        if (invalid is not null)
        {
            UpdateText.Text = $"镜像地址必须以 https:// 开头：{invalid}";
            return;
        }
        // Left as it was, it stays the built-in one, which later versions keep up to date.
        var builtIn = mirrors.Count == 0 || mirrors.SequenceEqual(Updater.BuiltInMirrors);
        _background.Change(Settings with { UpdateMirrors = builtIn ? null : mirrors });
        MirrorsBox.Text = string.Join("\r", Settings.UpdateMirrors ?? Updater.BuiltInMirrors);
        UpdateText.Text = builtIn ? "已恢复内置镜像列表。" : $"已保存 {mirrors.Count} 个镜像。";
    }
}
