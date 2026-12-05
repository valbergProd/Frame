using System.Diagnostics;
using System.Net.Http;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;

namespace Frame.App;

public partial class MainWindow
{
    internal const string UpdateRepository = "valbergProd/Frame";
    static readonly HttpClient updateClient = AppUpdates.CreateClient();
    static ReleaseVersion CurrentRelease => ReleaseVersion.Parse(typeof(MainWindow).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0])!;
    AppUpdate? availableUpdate;
    string? downloadedUpdate;
    string updateMessage = "Updates are downloaded only when you choose.";
    bool checkingUpdate;
    CancellationTokenSource? updateDownload;
    TextBlock? updateStatus, updateNotesText, updateNotesHeading;
    StackPanel? updateNotesPanel;
    Button? checkUpdateButton, downloadUpdateButton, installUpdateButton, cancelUpdateButton;

    void BuildUpdates(Panel general)
    {
        var box = new StackPanel(); var buttons = new WrapPanel();
        checkUpdateButton = ActionButton("Check for updates", async () => await CheckUpdates(false));
        downloadUpdateButton = ActionButton("Download update", async () => await DownloadUpdate());
        installUpdateButton = ActionButton("Install update", async () => await InstallUpdate());
        cancelUpdateButton = ActionButton("Cancel download", () => updateDownload?.Cancel());
        buttons.Children.Add(checkUpdateButton); buttons.Children.Add(downloadUpdateButton); buttons.Children.Add(installUpdateButton); buttons.Children.Add(cancelUpdateButton);
        box.Children.Add(buttons); updateStatus = MutedText(updateMessage, 11, new Thickness(0, 6, 0, 0)); box.Children.Add(updateStatus);
        // "What's new": the release notes of the available version (GitHub release body), shown as soon as an update is found.
        updateNotesHeading = Themed(new TextBlock { FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) }, TextBlock.ForegroundProperty, "Text"); updateNotesText = MutedText("", 11, new Thickness(0));
        updateNotesPanel = new StackPanel { Margin = new Thickness(0, 12, 0, 0), Visibility = Visibility.Collapsed };
        updateNotesPanel.Children.Add(updateNotesHeading); updateNotesPanel.Children.Add(updateNotesText);
        var fullNotes = ActionButton("Full release notes", () => { if (availableUpdate != null) OpenLink(availableUpdate.Notes.ToString()); }); fullNotes.HorizontalAlignment = HorizontalAlignment.Left; fullNotes.Margin = new Thickness(0, 6, 0, 0);
        updateNotesPanel.Children.Add(fullNotes); box.Children.Add(updateNotesPanel);
        Pair(general, "FRAME " + CurrentRelease, box, "Updates from the official FRAME release page"); RefreshUpdates();
    }
    void RefreshUpdates()
    {
        UpdateBadgeRefresh();   // the glowing sidebar note, also before Settings is built
        if (updateStatus == null) return;
        updateStatus.Text = updateMessage;
        if (updateNotesPanel != null) { updateNotesPanel.Visibility = availableUpdate != null ? Visibility.Visible : Visibility.Collapsed; updateNotesHeading!.Text = availableUpdate == null ? "" : "What's new in FRAME " + availableUpdate.Version; updateNotesText!.Text = availableUpdate?.Changelog is { Length: > 0 } c ? c : "See the full release notes for what changed."; }
        checkUpdateButton!.IsEnabled = !checkingUpdate && updateDownload == null;
        downloadUpdateButton!.Visibility = availableUpdate != null && downloadedUpdate == null && updateDownload == null ? Visibility.Visible : Visibility.Collapsed;
        installUpdateButton!.Visibility = downloadedUpdate != null ? Visibility.Visible : Visibility.Collapsed;
        cancelUpdateButton!.Visibility = updateDownload != null ? Visibility.Visible : Visibility.Collapsed;
    }
    async Task CheckUpdates(bool startup)
    {
        if (checkingUpdate || updateDownload != null || quitRequested) return;
        checkingUpdate = true; updateMessage = "Checking for updates…"; RefreshUpdates();
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var next = await new AppUpdates(updateClient, UpdateRepository).Check(CurrentRelease, timeout.Token);
            if (availableUpdate?.Version != next?.Version) downloadedUpdate = null;
            availableUpdate = next;
            updateMessage = next == null ? "No newer installer is published for this release channel." : "FRAME " + next.Version + " is available.";
            if (startup && next != null && !quitRequested) Notify(updateMessage + " Open Settings › General to update.");
        }
        catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException or System.Text.Json.JsonException or InvalidOperationException or FormatException or KeyNotFoundException)
        {
            updateMessage = "Could not check for updates. Try again later.";
            DiagnosticLog.Warning("updates", "Update check failed: " + e.Message);
        }
        finally { checkingUpdate = false; RefreshUpdates(); }
    }
    async Task DownloadUpdate()
    {
        if (availableUpdate is not { } next || updateDownload != null || quitRequested) return;
        updateDownload = new CancellationTokenSource(); updateMessage = "Downloading FRAME " + next.Version + "…"; RefreshUpdates();
        try
        {
            string directory = Path.Combine(data, "Updates", next.Version.ToString(), Guid.NewGuid().ToString("N"));
            var progress = new Progress<double>(fraction => { if (updateDownload == null) return; updateMessage = $"Downloading FRAME {next.Version} · {fraction:P0}"; RefreshUpdates(); });
            downloadedUpdate = await new AppUpdates(updateClient, UpdateRepository).Download(next, directory, progress, updateDownload.Token);
            updateMessage = "Update verified. Choose Install update: FRAME stops any recording first.";
        }
        catch (OperationCanceledException) { updateMessage = "Download cancelled. You can try again."; }
        catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException)
        { updateMessage = "Update download failed. " + e.Message; DiagnosticLog.Warning("updates", updateMessage); }
        finally { updateDownload.Dispose(); updateDownload = null; RefreshUpdates(); }
    }
    // What only the user can finish before an update is installed (null = nothing): an open Trim/Share editor or a running export is their work and is
    // never closed for them. Recordings are not in this list: Install update stops them itself (Shadow Recording first, then FRAME's normal exit
    // saves a manual or Advanced capture recording), so the user does not have to stop anything by hand.
    string? UpdateInstallBlocker() =>
        Application.Current.Windows.OfType<Window>().Any(w => w is TrimWindow or ShareWindow) ? "Close the Trim or Share window, then choose Install update again."
        : ShareExportJob.Busy ? "An export is still running. Choose Install update again when it has finished."
        : null;
    bool installingUpdate;
    string? updateHandoffReport; Action? onInstallerStarting;   // diagnostics only (--update-install-test): hand off to the test helper instead of Setup
    async Task InstallUpdate()
    {
        if (downloadedUpdate == null || availableUpdate == null || quitRequested || installingUpdate) return;
        if (UpdateInstallBlocker() is { } blocker) { updateMessage = blocker; RefreshUpdates(); QuietDialog.Inform(this, "Install FRAME " + availableUpdate.Version, blocker); return; }
        var stops = new List<string>();
        if (engine.Replay) stops.Add("Shadow Recording is stopped first. Moments you have not saved are not kept.");
        if (engine.State is RecordingState.Recording or RecordingState.Paused) stops.Add("The manual recording is stopped and saved.");
        if (AdvancedRecording) stops.Add("The Advanced capture recording is stopped and saved.");
        string notes = availableUpdate.Changelog.Length > 700 ? availableUpdate.Changelog[..700].TrimEnd() + "…" : availableUpdate.Changelog;
        string message = "FRAME will close and open the update installer. Your settings and recordings will be kept."
            + (stops.Count > 0 ? "\n\n" + string.Join("\n", stops) : "") + (notes.Length > 0 ? "\n\nWhat's new:\n" + notes : "");
        if (!QuietDialog.Confirm(this, "Install FRAME " + availableUpdate.Version, message, "Close and install")) return;
        installingUpdate = true;
        try
        {
            // A save that is in progress finishes first (the action gate), then Shadow Recording is stopped the normal way.
            updateMessage = engine.Replay ? "Stopping Shadow Recording…" : "Preparing the update…"; RefreshUpdates();
            await actions.WaitAsync();
            try { if (engine.Replay && !quitRequested) await ToggleShadow(); }
            finally { actions.Release(); }
            if (quitRequested) return;
            if (UpdateInstallBlocker() is { } late) { updateMessage = late; RefreshUpdates(); return; }   // an editor was opened meanwhile
            DiagnosticLog.Write("updates", $"Installing FRAME {availableUpdate.Version}: Shadow stopped, state {engine.State}, Advanced recording {AdvancedRecording}");
            onInstallerStarting?.Invoke();
            UpdateInstaller.Start(downloadedUpdate, availableUpdate, updateHandoffReport);
            await Quit();   // finalizes and saves a manual or Advanced capture recording before FRAME closes
        }
        catch (Exception e)
        {
            DiagnosticLog.Warning("updates", "Install update failed: " + e.Message);
            if (!quitRequested) { updateMessage = "Could not install the update. " + e.Message; RefreshUpdates(); }
        }
        finally { installingUpdate = false; }
    }
    async Task ValidateUpdateControls(string report)
    {
        var checks = new List<object>();
        void Check(string name, bool passed) => checks.Add(new { name, passed });
        Check("Initial state: check available, download and install hidden", checkUpdateButton!.IsEnabled && downloadUpdateButton!.Visibility == Visibility.Collapsed && installUpdateButton!.Visibility == Visibility.Collapsed);
        availableUpdate = new(ReleaseVersion.Parse("9.0.0-beta")!, new Uri("https://github.com/" + UpdateRepository), new Uri("https://github.com/" + UpdateRepository), "FRAME-9.0.0-Beta-Setup.exe", 1, new string('0', 64)); RefreshUpdates();
        Check("New version enables download", downloadUpdateButton!.Visibility == Visibility.Visible && installUpdateButton!.Visibility == Visibility.Collapsed);
        updateDownload = new CancellationTokenSource(); RefreshUpdates();
        Check("During download: check disabled, cancel visible", !checkUpdateButton.IsEnabled && cancelUpdateButton!.Visibility == Visibility.Visible && downloadUpdateButton.Visibility == Visibility.Collapsed);
        updateDownload.Dispose(); updateDownload = null; downloadedUpdate = "diagnostic-only"; RefreshUpdates();
        Check("Verified download exposes install", installUpdateButton!.Visibility == Visibility.Visible && cancelUpdateButton!.Visibility == Visibility.Collapsed);
        Check("Recording or a save in progress no longer blocks Install update (it stops them itself); only an open editor or an export does", UpdateInstallBlocker() == null);
        availableUpdate = null; downloadedUpdate = null; RefreshUpdates();
        Check("Reset returns to initial state", checkUpdateButton.IsEnabled && installUpdateButton.Visibility == Visibility.Collapsed);
        await File.WriteAllTextAsync(report, System.Text.Json.JsonSerializer.Serialize(checks, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
    }
}
