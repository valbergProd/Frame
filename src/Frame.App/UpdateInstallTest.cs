using System.Security.Cryptography;
using System.Text.Json;
using Frame.Core;

namespace Frame.App;

// Diagnostics (--update-install-test <json> --data <isolated folder>): Install update while Shadow Recording runs. Starts Shadow Recording, offers a
// real installer (--installer) as the update, answers the confirmation itself and hands off to the update helper in its test mode
// (--update-handoff-test: it checks the ticket and waits for FRAME to exit, but never starts an installer). Expected: Install update stops Shadow
// Recording first, then hands off and closes FRAME. The report is written just before the hand-off; the helper writes <json>.handoff.json after FRAME exited.
public partial class MainWindow
{
    async Task UpdateInstallTest(string report)
    {
        var checks = new List<object>();
        void Check(string name, bool passed, object? detail = null) { checks.Add(new { name, passed, detail }); DiagnosticLog.Write("update-install-test", (passed ? "ok: " : "FAIL: ") + name); }
        void Write() => File.WriteAllText(report, JsonSerializer.Serialize(new { passed = checks.Count(c => (bool)c.GetType().GetProperty("passed")!.GetValue(c)!), total = checks.Count, checks }, new JsonSerializerOptions { WriteIndented = true }));
        try
        {
            Check("Isolated data folder", args.Contains("--data"));
            Check("Media engine ready", ready);
            if (!engine.Replay) await Act(ToggleShadow);
            for (int i = 0; i < 60 && !engine.Replay; i++) await Task.Delay(250);
            await Task.Delay(1500);   // a little history, like a real session
            Check("Shadow Recording runs before Install update", engine.Replay);
            // --installer <FRAME-x.y.z-Setup.exe>: a real installer (copied into the isolated folder) so the helper's own checks pass too; it is never started.
            string source = Array.IndexOf(args, "--installer") is int ix and >= 0 ? args[ix + 1] : throw new InvalidOperationException("Give --installer <FRAME-x.y.z-Setup.exe>.");
            var info = System.Diagnostics.FileVersionInfo.GetVersionInfo(source); string version = $"{info.FileMajorPart}.{info.FileMinorPart}.{info.FileBuildPart}";
            string folder = Path.Combine(data, "Updates", version, Guid.NewGuid().ToString("N")); Directory.CreateDirectory(folder);
            string installer = Path.Combine(folder, Path.GetFileName(source)); File.Copy(source, installer); byte[] bytes = await File.ReadAllBytesAsync(installer);
            var home = new Uri("https://github.com/" + UpdateRepository);
            availableUpdate = new(ReleaseVersion.Parse(version)!, home, home, Path.GetFileName(installer), bytes.Length, Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant()); downloadedUpdate = installer; RefreshUpdates();
            Check("A running recording does not block Install update (only an open editor or an export does)", UpdateInstallBlocker() == null);
            bool handedOff = false;
            onInstallerStarting = () =>
            {
                handedOff = true;
                Check("Install update stopped Shadow Recording before handing off to the installer", !engine.Replay, new { replay = engine.Replay, state = engine.State.ToString() });
                Write();
            };
            updateHandoffReport = report + ".handoff.json"; QuietDialog.TestAnswer = true;
            await InstallUpdate();   // closes FRAME after the hand-off
            if (!handedOff) { Check("Install update reached the hand-off", false, updateMessage); Write(); }
        }
        catch (Exception e) { checks.Add(new { name = "Exception", passed = false, detail = e.ToString() }); Write(); }
        finally { QuietDialog.TestAnswer = null; }
    }
}
