using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Velopack;
using VigilWatt.Core.Utils;

namespace VigilWatt.App.Services;

/// <summary>
/// 功 能： 更新下载共用 UI（进度对话框 + 状态/托盘提示）。
/// 2026/10/16 14:40:00 xliu
/// 确认框关掉后原先只剩状态一行小字，用户不知道是否在下。
/// </summary>
internal static class UpdateDownloadUi
{
    /// <summary>关于页进度条等旁路订阅；Percent 在 Active=false 时无意义。</summary>
    public static event Action<bool, int, string>? ProgressChanged;

    /// <summary>弹进度框、下载、成功则 ApplyAndRestart（进程会退出）；失败抛异常。</summary>
    public static async Task DownloadAndApplyAsync(UpdateService svc, UpdateInfo info, XamlRoot? xamlRoot)
    {
        var version = info.TargetFullRelease.Version.ToString();
        var dispatcher = DispatcherQueue.GetForCurrentThread()
            ?? throw new InvalidOperationException("更新下载必须在 UI 线程启动");

        var statusText = new TextBlock
        {
            Text = "正在准备下载…",
            TextWrapping = TextWrapping.Wrap,
        };
        var bar = new ProgressBar
        {
            Minimum = 0,
            Maximum = 100,
            IsIndeterminate = true,
            Height = 8,
        };
        var panel = new StackPanel { Spacing = 12 };
        panel.Children.Add(statusText);
        panel.Children.Add(bar);

        var dialog = new ContentDialog
        {
            Title = "正在下载版本 " + version,
            Content = panel,
            XamlRoot = xamlRoot,
        };
        var allowClose = false;
        dialog.Closing += (_, e) =>
        {
            if (!allowClose) e.Cancel = true;
        };

        Publish(true, 0, $"正在下载版本 {version}…");
        App.UpdateStatusMessage = $"正在下载版本 {version}…";

        Task showTask = xamlRoot == null ? Task.CompletedTask : dialog.ShowAsync().AsTask();
        var sw = Stopwatch.StartNew();
        var lastUiMs = -1L;
        var lastLogBucket = -1;
        // Velopack 按文件报 0–100，下完 delta 再下 full 会从 0 重来；只展示高水位，避免进度条倒退
        var lastRaw = -1;
        var highWater = 0;
        var stage = 1;
        var gate = new object();

        try
        {
            await svc.DownloadAsync(info, pct =>
            {
                int display;
                int stageNow;
                lock (gate)
                {
                    // 明显回退 = 新开一段下载（阈值别太紧，避免抖动误判）
                    if (lastRaw >= 0 && pct + 8 < lastRaw && lastRaw >= 15)
                        stage++;
                    lastRaw = pct;
                    if (pct > highWater) highWater = pct;
                    display = highWater;
                    stageNow = stage;
                }

                var now = sw.ElapsedMilliseconds;
                var bucket = display / 10;
                if (bucket != lastLogBucket)
                {
                    lastLogBucket = bucket;
                    Log.Info(stageNow > 1
                        ? $"更新下载进度 {display}%（原始 {pct}%，第 {stageNow} 段）"
                        : $"更新下载进度 {display}%");
                }
                if (display < 100 && lastUiMs >= 0 && now - lastUiMs < 300) return;
                lastUiMs = now;

                var msg = stageNow > 1
                    ? $"正在下载版本 {version}… {display}%（第 {stageNow} 段）"
                    : $"正在下载版本 {version}… {display}%";
                var displayCopy = display;
                dispatcher.TryEnqueue(() =>
                {
                    // 队列乱序时拒绝把条往回调退
                    if (allowClose || (!bar.IsIndeterminate && displayCopy < bar.Value)) return;
                    bar.IsIndeterminate = false;
                    bar.Value = Math.Clamp(displayCopy, 0, 100);
                    statusText.Text = msg;
                    Publish(true, displayCopy, msg);
                    App.UpdateStatusMessage = msg;
                });
            }).ConfigureAwait(true);

            allowClose = true;
            if (xamlRoot != null) dialog.Hide();
            try { await showTask.ConfigureAwait(true); } catch { /* Hide 后偶发取消 */ }

            var done = $"版本 {version} 下载完成，正在重启应用…";
            Publish(false, 100, done);
            App.UpdateStatusMessage = done;

            Log.Info($"版本 {version} 下载完成，开始应用并重启");
            svc.ApplyAndRestart(info);
        }
        catch (Exception ex)
        {
            allowClose = true;
            try { if (xamlRoot != null) dialog.Hide(); } catch { /* 对话框可能已关 */ }
            try { await showTask.ConfigureAwait(true); } catch { /* ignore */ }

            var fail = "更新安装失败：" + ex.Message;
            Publish(false, 0, fail);
            App.UpdateStatusMessage = fail;
            throw;
        }
    }

    private static void Publish(bool active, int percent, string message) =>
        ProgressChanged?.Invoke(active, percent, message);
}
