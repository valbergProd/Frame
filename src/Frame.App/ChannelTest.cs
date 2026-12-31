using System.Text.Json;

namespace Frame.App;

public partial class MainWindow
{
    sealed class OneSide(int channel, double level) : IAudioSource
    {
        long frame;
        public Exception? Failure => null;
        public Task Start() => Task.CompletedTask;
        public int Limit(int maxSamples) => 0;
        public void Mix(float[] output)
        {
            for (int i = channel; i < output.Length; i += 2)
                output[i] += (float)(level * Math.Sin(2 * Math.PI * 1000 * frame++ / 48000));
        }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    async Task ChannelTest(string report)
    {
        if (!ready || !Path.GetFullPath(settings.OutputDirectory).StartsWith(Path.GetFullPath(data) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Use isolated capture settings and test folders.");
        var results = new List<object>();
        void Check(string name, bool passed, object detail)
        {
            results.Add(new { name, passed, detail });
            File.WriteAllText(report, JsonSerializer.Serialize(results));
        }
        string exe = Backend.Resolve(settings.FfmpegPath);
        string probe = Path.Combine(Path.GetDirectoryName(exe)!, "ffprobe.exe");
        async Task Inspect(string label, string file, int track, int channels, double left, double right)
        {
            var layout = await Backend.Run(probe, ["-v","error","-select_streams",$"a:{track}","-show_entries","stream=channels","-of","csv=p=0",file]);
            string raw = Path.Combine(data, Guid.NewGuid().ToString("N")+".pcm");
            var decode = await Backend.Run(exe, ["-v","error","-ss","0.8","-i",file,"-t","0.6","-map",$"0:a:{track}","-ac","2","-f","f32le",raw]);
            if (decode.Code != 0) throw new IOException(decode.Text);
            var bytes = await File.ReadAllBytesAsync(raw);
            int count = bytes.Length/8;
            double Rms(int c) => Math.Sqrt(Enumerable.Range(0,count).Average(i => Math.Pow(BitConverter.ToSingle(bytes,i*8+c*4),2)));
            double l = Rms(0), r = Rms(1);
            bool Near(double a, double b) => b == 0 ? a < .002 : Math.Abs(a-b) < b*.25;
            Check(label, layout.Text.Trim() == channels.ToString() && count > 20000 && Near(l,left) && Near(r,right),
                new { channels = layout.Text.Trim(), l, r, count });
        }
        var (window, motion) = TestSourceWindow("FRAME channel test",480,300);
        window.Show(); motion.Start();
        try
        {
            await Task.Delay(400);
            AudioPipe.SourceFactory = (kind,_) => kind == AudioSourceKind.Desktop ? new OneSide(0,.4) : new OneSide(1,.2);
            var target = TestTarget(window,"Channels");
            var profile = CloneSettings();
            profile.DesktopAudio = true; profile.Microphone = false; profile.DesktopMono = false;
            profile.MicrophoneMono = true; profile.SeparateAudio = false;
            profile.Fps = 30; profile.OutputHeight = 0; profile.BitrateMbps = 6; profile.ReplaySeconds = 30;
            var encoder = ChooseEncoder();
            async Task<string> Manual(Settings current, bool fast = false)
            {
                await using var recorder = new CaptureCoordinator(Path.Combine(data,"ChannelSessions")) { FastFinish = fast };
                await recorder.StartRecording(current,encoder,[target]); await Task.Delay(2800);
                return (await recorder.StopRecording()).Single();
            }
            await Inspect("Stereo keeps desktop left only",await Manual(profile),0,2,.283,0);
            profile.DesktopAudio = false; profile.Microphone = true;
            await Inspect("Right-only microphone becomes mono",await Manual(profile),0,1,.05,.05);
            profile.DesktopAudio = true;
            await Inspect("Mixed stereo desktop and centered mic",await Manual(profile),0,2,.354,.071);
            profile.SeparateAudio = true;
            var split = await Manual(profile);
            await Inspect("Split mix retains stereo",split,0,2,.354,.071);
            await Inspect("Independent stereo desktop",split,1,2,.283,0);
            await Inspect("Independent mono microphone",split,2,1,.05,.05);
            profile.DesktopMono = true;
            var mono = await Manual(profile);
            await Inspect("Both mono, mix",mono,0,1,.15,.15);
            await Inspect("Both mono, desktop",mono,1,1,.1,.1);
            await Inspect("Both mono, mic",mono,2,1,.05,.05);
            profile.Microphone = false; profile.SeparateAudio = false;
            await using (var shadow = new CaptureCoordinator(Path.Combine(data,"ChannelSessions")))
            {
                await shadow.SetReplay(true,profile,encoder,[target]); await Task.Delay(3500);
                await Inspect("Shadow mono", (await shadow.SaveReplay()).Single(),0,1,.1,.1);
            }
            profile.AdvancedMono = true; profile.QuickVideosDirectory = Path.Combine(data,"Advanced");
            await Inspect("Advanced mono",await Manual(profile.ForVideo(true),true),0,1,.1,.1);
            string message = "";
            await MeasureSignal(new OneSide(1,.2),(_,text) => message = text,CancellationToken.None);
            Check("Recording check suggests mono on right-only audio",message.Contains("Right channel only") && message.Contains("Mono"),message);
        }
        finally { AudioPipe.SourceFactory = null; motion.Stop(); window.Close(); }
    }
}
