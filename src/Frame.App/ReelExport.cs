using System.Diagnostics;

namespace Frame.App;

internal sealed record ReelCut(string Path, MediaInfo Media, double Start, double End)
{
    public override string ToString() => $"{System.IO.Path.GetFileName(Path)}   ·   {RecoveryCatalog.Clock(Start)} – {RecoveryCatalog.Clock(End)}";
}
internal sealed record PrivacyBox(int Left, int Top, int Width, int Height)
{
    public string Filter(int width, int height)
    {
        if (Left is < 0 or >= 100 || Top is < 0 or >= 100 || Width is < 1 or > 100 || Height is < 1 or > 100 ||
            Left+Width > 100 || Top+Height > 100) throw new ArgumentException("Keep the mask within the frame (0–100%).");
        int x = Left*width/100, y = Top*height/100;
        return $",drawbox=x={x}:y={y}:w={((Left+Width)*width+99)/100-x}:h={((Top+Height)*height+99)/100-y}:color=black:t=fill";
    }
}
internal sealed record ReelOptions(int TargetMb = 0, int MaxHeight = 0, int Mix = 100, int Desktop = 100, int Mic = 100, PrivacyBox? Mask = null);
internal static class ReelExport
{
    internal static string VideoFilter(MediaInfo first, ReelOptions options)
    {
        int w = first.Width & ~1, h = first.Height & ~1;
        if (options.MaxHeight > 0 && h > options.MaxHeight)
        {
            w = Math.Max(2,(int)Math.Round(w*(double)options.MaxHeight/h/2)*2); h = options.MaxHeight;
        }
        string fps = Backend.F(Math.Clamp(first.Fps, 1, 120));
        string mask = options.Mask?.Filter(w,h) ?? "";
        return $"scale={w}:{h}:force_original_aspect_ratio=decrease,pad={w}:{h}:(ow-iw)/2:(oh-ih)/2,setsar=1,fps={fps},format=yuv420p{mask}";
    }
    internal static async Task<bool> HasStems(string exe, string path)
    {
        var result = await Backend.Run(Path.Combine(Path.GetDirectoryName(exe)!,"ffprobe.exe"),
            ["-v","error","-select_streams","a","-show_entries","stream_tags=handler_name","-of","csv=p=0",path]);
        return result.Code == 0 && result.Text.Split(new[] { '\r','\n' },StringSplitOptions.RemoveEmptyEntries)
            .SequenceEqual(["FRAME Mix","FRAME Desktop","FRAME Microphone"]);
    }
    public static async Task<string> Write(string exe, string folder, ReelCut[] cuts, CancellationToken token, ReelOptions? options = null)
    {
        options ??= new();
        if (options.TargetMb is < 0 or > 100000 || options.MaxHeight is not (0 or 1080 or 720 or 480) ||
            new[] { options.Mix,options.Desktop,options.Mic }.Any(v => v is < 0 or > 200))
            throw new ArgumentException("Check export size, resolution and volume.");
        long cap = options.TargetMb * 1000000L;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            var result = await TryWrite(exe,folder,cuts,token,options,cap,attempt);
            if (result != null) return result;
        }
        throw new IOException("Size limit exceeded after three attempts. Select a lower resolution, shorter clip or larger target.");
    }
    static async Task<string?> TryWrite(string exe, string folder, ReelCut[] cuts, CancellationToken token, ReelOptions options, long cap, int attempt)
    {
        if (cuts.Length == 0 || cuts.Any(c => !double.IsFinite(c.Start + c.End) || c.Start < 0 || c.End > c.Media.Duration + .001 || c.End - c.Start < .05))
            throw new IOException("Select at least 0.05 seconds per clip within the recording.");
        var first = cuts[0].Media;
        string video = VideoFilter(first,options);
        bool audio = cuts.Any(c => c.Media.HasAudio);
        double seconds = cuts.Sum(c => c.End-c.Start);
        int rate = cap == 0 ? 0 : (int)Math.Min(200000, Math.Floor((cap*.00745/seconds-(audio ? 192 : 0))*Math.Pow(.72,attempt)));
        if (cap != 0 && rate < 100) throw new IOException("Target too small. Shorten the clip or increase the maximum size.");
        var stems = new Dictionary<string,bool>(StringComparer.OrdinalIgnoreCase);
        string partial = Files.ReservePartial(folder);
        string dir = Path.Combine(folder, ".reel-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            var lines = new List<string>();
            foreach (var cut in cuts)
            {
                token.ThrowIfCancellationRequested();
                string length = Backend.F(cut.End-cut.Start);
                string name = $"cut-{lines.Count}.mkv";
                var args = new List<string> { "-v","error","-n","-ss",Backend.F(cut.Start),"-t",length,"-i",cut.Path };
                if (audio && !cut.Media.HasAudio) args.AddRange(["-f","lavfi","-i","anullsrc=r=48000:cl=stereo"]);
                args.AddRange(["-map","0:v:0","-vf",video,
                    "-c:v","libx264","-preset","veryfast"]);
                if (rate > 0) args.AddRange(["-b:v",$"{rate}k","-maxrate",$"{rate}k","-bufsize",$"{rate}k"]);
                else args.AddRange(["-crf","18"]);
                if (audio)
                {
                    if (!stems.TryGetValue(cut.Path,out bool split))
                        stems[cut.Path] = split = cut.Media.HasAudio && await HasStems(exe,cut.Path);
                    string volume = $"volume={Backend.F(options.Mix/100d)},aresample=48000,apad";
                    if (split)
                    {
                        var graph = $"[0:a:1]aformat=channel_layouts=stereo,volume={Backend.F(options.Desktop/100d)}[d];[0:a:2]aformat=channel_layouts=stereo,volume={Backend.F(options.Mic/100d)}[m];[d][m]amix=inputs=2:normalize=0,{volume}[out]";
                        args.AddRange(["-filter_complex",graph,"-map","[out]"]);
                    }
                    else args.AddRange(["-map",cut.Media.HasAudio ? "0:a:0" : "1:a:0","-af",volume]);
                    args.AddRange(["-ac","2","-c:a","pcm_s16le"]);
                }
                args.AddRange(["-t",length,Path.Combine(dir,name)]);
                await Encode(args);
                lines.Add($"file '{name}'\nduration {length}");
            }
            var list = Path.Combine(dir,"clips.txt");
            await File.WriteAllLinesAsync(list,lines,token);
            var join = new List<string> { "-v","error","-y","-f","concat","-safe","1","-i",list,"-c:v","copy" };
            if (audio) join.AddRange(["-c:a","aac","-b:a","192k"]);
            join.AddRange(["-movflags","+faststart",partial]);
            await Encode(join);
            await Backend.Verify(exe,partial,cuts.Sum(c => c.End-c.Start));
            token.ThrowIfCancellationRequested();
            if (cap > 0 && new FileInfo(partial).Length > cap) return null;
            return Files.PublishVideo(partial, cuts.Length > 1 ? "Highlights" : "Clip");
        }
        finally
        {
            try { if (File.Exists(partial)) File.Delete(partial); if (Directory.Exists(dir)) Directory.Delete(dir,true); }
            catch (Exception ex) { DiagnosticLog.Warning("reel","Temporary files could not be removed",ex); }
        }
        async Task Encode(List<string> args)
        {
            token.ThrowIfCancellationRequested();
            var result = await Backend.Run(exe,args,3600,ProcessPriorityClass.BelowNormal);
            if (result.Code != 0) throw new IOException("Could not export the selected clips. " + result.Text);
        }
    }
}
