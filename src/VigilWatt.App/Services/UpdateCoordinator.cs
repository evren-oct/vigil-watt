using VigilWatt.Core.Notifications;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Velopack;
using VigilWatt.Core.Utils;

using VigilWatt.App.Localization;
namespace VigilWatt.App.Services;

/// <summary>
/// 功 能： 在 UI 线程串行执行启动和手动更新，共享检查源与确认事务。
/// 2026/12/29 23:34:44 agent
/// </summary>
internal sealed class UpdateCoordinator : IDisposable
{
    private readonly IslandController _owner;
    private readonly DispatcherQueueTimer _retry;
    private readonly UpdateConfirmation _confirmation = new();
    internal long Ticket { get; private set; }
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
                App.UpdateStatusMessage = Strings.Current.Get("S_24da32d0e5");
                return;
            }
            App.UpdateStatusMessage = Strings.Current.Get("S_c8bea479ed");
            _info = await _service.CheckAsync();
            if (_disposed) return;
            if (_info == null)
            {
                Stage = UpdateStage.Idle;
                App.UpdateStatusMessage = Strings.Current.Format("S_7cdaf0d23f", _service.CurrentVersion, _service.SourceName);
                return;
            }
            Stage = UpdateStage.Available;
            App.UpdateStatusMessage = Strings.Current.Format("S_04cd15e624", Version, _service.SourceName);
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
        var foreground = !App.Services.Settings.StartMinimized && App.Services.MainWindow?.AppWindow.IsVisible == true;
        var route = NotificationDelivery.Update(_owner.Options.UpdateChannel, _owner.QuietNow(), _owner.Visible, foreground);
        if (route == Delivery.Manual) return;
        if (route == Delivery.Wait) { Defer(); return; }
        if (route == Delivery.Island && _owner.OfferUpdate()) { _island = true; return; }
        _island = false;
        if (route == Delivery.System || !foreground) App.Services.Tray.ShowUpdateAvailable(Version);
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
        Ticket = _confirmation.Begin();
        Stage = UpdateStage.Confirming;
        try
        {
            if (!await UpdatePrompt.ShowAsync(_service!, _info!, root, Strings.Current.Get("S_479fcc1cc0")))
            {
                Later();
                return;
            }
            await InstallAsync(Ticket, root);
        }
        catch (Exception ex) { Failed(ex); }
    }

    internal void Details()
    {
        if (!_island || Stage != UpdateStage.Available) return;
        Ticket = _confirmation.Begin();
        Stage = UpdateStage.Confirming;
        _owner.UpdateChanged();
    }

    internal void Later()
    {
        _confirmation.Cancel();
        _island = false;
        if (Stage is UpdateStage.Available or UpdateStage.Confirming)
        {
            App.UpdateStatusMessage = Strings.Current.Format("S_4e3f70279f", Version);
            Stage = UpdateStage.Idle;
        }
    }

    internal async Task InstallAsync(long ticket, XamlRoot? modal = null)
    {
        if (_disposed || Stage != UpdateStage.Confirming || _info == null || _service?.IsInstalled != true ||
            (modal == null && !_island) || !_confirmation.Consume(ticket, _service.IsInstalled)) return;
        Stage = UpdateStage.Downloading;
        Percent = 0;
        Message = Strings.Current.Get("S_5b612cbd3a");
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
        Message = (Stage == UpdateStage.Checking ? Strings.Current.Get("S_4c790c1808") : Strings.Current.Get("S_a39977f860")) + ex.Message;
        _confirmation.Cancel();
        Stage = UpdateStage.Failed;
        Log.Warn(Message);
        App.UpdateStatusMessage = Message;
        if (_island) _owner.UpdateChanged();
        else if (!_manual) App.Services.Tray.ShowUpdateDownloadFailed(ex.Message);
    }

    public void Dispose()
    {
        _confirmation.Cancel();
        _disposed = true;
        _retry.Stop();
        UpdateDownloadUi.ProgressChanged -= Progress;
    }
}

internal enum UpdateStage { Idle, Checking, Available, Confirming, Downloading, Applying, Failed }
