using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Velopack;
using VigilWatt.Core.Utils;

namespace VigilWatt.App.Services;

/// <summary>
/// 功 能： 在 UI 线程串行执行启动和手动更新，共享检查源与确认事务。
/// 2026/12/29 23:34:44 agent
/// </summary>
internal sealed class UpdateCoordinator : IDisposable
{
    private readonly IslandController _owner;
    private readonly DispatcherQueueTimer _retry;
    private UpdateService? _service;
    private UpdateInfo? _info;
    private bool _manual, _disposed, _island, _deferred;
    internal UpdateStage Stage { get; private set; }
    internal string Version => _info?.TargetFullRelease.Version.ToString() ?? "";
    internal string Summary => $"{_service?.CurrentVersion} → {Version} · {_service?.SourceName}";
    internal string? Notes => _info?.TargetFullRelease.NotesMarkdown;
    internal string Message { get; private set; } = "";
    internal int Percent { get; private set; }

    internal UpdateCoordinator(IslandController owner)
    {
        _owner = owner;
        _retry = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _retry.Interval = TimeSpan.FromSeconds(4);
        _retry.Tick += (_, _) => Resume();
        UpdateDownloadUi.ProgressChanged += Progress;
    }

    internal async Task CheckAsync(bool manual)
    {
        if (_disposed || Stage is UpdateStage.Downloading or UpdateStage.Applying) return;
        if (Stage == UpdateStage.Checking) { _manual |= manual; return; }
        if (Stage == UpdateStage.Confirming)
        {
            if (_island && manual) _owner.Focus();
            return;
        }
        try
        {
            _manual = manual;
            if (manual && Stage == UpdateStage.Available)
            {
                _owner.ClearUpdate();
                await PromptAsync();
                return;
            }
            _owner.ClearUpdate();
            _retry.Stop();
            _island = _deferred = false;
            Stage = UpdateStage.Checking;
            _service = new UpdateService();
            _info = null;
            if (!_service.IsInstalled)
            {
                Stage = UpdateStage.Idle;
                App.UpdateStatusMessage = "当前是未安装的运行副本，无法自动安装更新";
                return;
            }
            App.UpdateStatusMessage = "正在检查更新…";
            _info = await _service.CheckAsync();
            if (_disposed) return;
            if (_info == null)
            {
                Stage = UpdateStage.Idle;
                App.UpdateStatusMessage = $"已是最新版本（{_service.CurrentVersion} · {_service.SourceName}）";
                return;
            }
            Stage = UpdateStage.Available;
            App.UpdateStatusMessage = $"发现新版本 {Version} · {_service.SourceName}";
            if (_manual) await PromptAsync();
            else Route();
        }
        catch (Exception ex) { Failed(ex); }
    }

    internal void Defer()
    {
        _deferred = true;
        _retry.Start();
    }

    internal void Resume()
    {
        if (!_disposed && _deferred && Stage == UpdateStage.Available) Route();
    }

    private void Route()
    {
        _deferred = false;
        _retry.Stop();
        if (_owner.Options.UpdateChannel == 2) return;
        if (_owner.QuietNow()) { Defer(); return; }
        if (_owner.Options.UpdateChannel == 0 && _owner.OfferUpdate()) { _island = true; return; }
        _island = false;
        if (_owner.Options.UpdateChannel == 1 || App.Services.Settings.StartMinimized ||
            App.Services.MainWindow?.AppWindow.IsVisible != true)
            App.Services.Tray.ShowUpdateAvailable(Version);
        else _ = PromptAsync();
    }

    private async Task PromptAsync()
    {
        _retry.Stop();
        _deferred = _island = false;
        if (App.Services.MainWindow?.Content is not FrameworkElement { XamlRoot: { } root })
        {
            Stage = UpdateStage.Available;
            Defer();
            return;
        }
        Stage = UpdateStage.Confirming;
        try
        {
            if (!await UpdatePrompt.ShowAsync(_service!, _info!, root, "稍后"))
            {
                Later();
                return;
            }
            await InstallAsync(root);
        }
        catch (Exception ex) { Failed(ex); }
    }

    internal void Details()
    {
        if (!_island || Stage != UpdateStage.Available) return;
        Stage = UpdateStage.Confirming;
        _owner.UpdateChanged();
    }

    internal void Later()
    {
        _island = false;
        if (Stage is UpdateStage.Available or UpdateStage.Confirming)
        {
            App.UpdateStatusMessage = $"已选择稍后安装版本 {Version}";
            Stage = UpdateStage.Idle;
        }
    }

    internal async Task InstallAsync(XamlRoot? modal = null)
    {
        if (_disposed || Stage != UpdateStage.Confirming || _info == null || _service?.IsInstalled != true ||
            (modal == null && !_island)) return;
        Stage = UpdateStage.Downloading;
        Percent = 0;
        Message = "正在准备下载…";
        try
        {
            if (_island) _owner.UpdateChanged();
            await UpdateDownloadUi.DownloadAndApplyAsync(_service, _info, modal);
        }
        catch (Exception ex) { Failed(ex); }
    }

    private void Progress(bool active, int percent, string message)
    {
        if (_disposed || Stage != UpdateStage.Downloading) return;
        if (!active && percent != 100) return;
        if (!active) Stage = UpdateStage.Applying;
        Message = message;
        Percent = percent;
        if (_island) _owner.UpdateChanged();
    }

    private void Failed(Exception ex)
    {
        if (_disposed) return;
        Message = (Stage == UpdateStage.Checking ? "检查更新失败：" : "更新安装失败：") + ex.Message;
        Stage = UpdateStage.Failed;
        Log.Warn(Message);
        App.UpdateStatusMessage = Message;
        if (_island) _owner.UpdateChanged();
        else App.Services.Tray.ShowUpdateDownloadFailed(ex.Message);
    }

    public void Dispose()
    {
        _disposed = true;
        _retry.Stop();
        UpdateDownloadUi.ProgressChanged -= Progress;
    }
}

internal enum UpdateStage { Idle, Checking, Available, Confirming, Downloading, Applying, Failed }
