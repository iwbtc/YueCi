namespace SpikeCut;

// Screen capture may stop producing frames while a fullscreen window is hidden.
// Use the actual video timestamps for keys, marks and audio. Repeating the last
// frame for an entire trip to the desktop can otherwise exhaust the audio ring.
internal sealed class CaptureClock(int fps,int seconds,Func<long,long,int,byte[]>? audio)
{
    const int Rate=48000;
    readonly int frames=Rate*seconds;
    readonly object gate=new();
    long anchor,lastWall,position;
    int next;
    readonly Dictionary<int,(byte[] Data,int Length)> prefixes=new();

    // WGC throttles window updates against the compositor. Asking for
    // exactly 50 can yield a 20.8 or 25 ms interval on a 240 Hz panel.
    // Leave headroom over 240 Hz so even slightly early refreshes arrive.
    // The ceiling is NOT an encoding rate. Decimate on the GPU before
    // any CPU transfer, and keep the original audio/key clock upstream.
    internal static int InputLimit(int fps, bool cpu, bool light = false) =>
        cpu || fps <= 30 ? 64 : light && fps == 50 ? 144 : 300;

    internal static string Source(IntPtr hwnd, int fps, bool cpu, bool light = false)
    {
        int limit = InputLimit(fps,cpu,light);
        return $"gfxcapture=hwnd={hwnd}:max_framerate={limit}:width=-2:height=-2:capture_cursor=0:display_border=1:resize_mode=scale_aspect,"
            + Filter(fps) + (cpu ? ",hwdownload,format=bgra,format=yuv420p" : "");
    }

    // Normalize to integer microseconds before showinfo. Collapse a gap over
    // half a second to a single frame; ordinary 50 Hz timing is untouched.
    internal static string Filter(int fps) =>
        $"settb=AVTB,setpts='if(isnan(PREV_INPTS),0,PREV_OUTPTS+if(gt(PTS-PREV_INPTS,500000),{(int)Math.Round(1e6/fps)},PTS-PREV_INPTS))',showinfo=checksum=0,fps={fps}";
    internal long LastWall=>Interlocked.Read(ref lastWall);
    internal double Time=>Interlocked.Read(ref position)/1e6;

    internal void Observe(string line,long now)
    {
        int start=line.IndexOf(" pts:",StringComparison.Ordinal);
        if(start<0)return;
        var field=line.AsSpan(start+5).TrimStart();
        int stop=field.IndexOf(' ');
        if(stop>0&&long.TryParse(field[..stop],out long us)&&us>=0)Frame(us,now);
    }
    internal void Frame(long us,long now)
    {
        lock(gate){
            long origin=now-us*10;
            if(lastWall==0)anchor=origin;
            else if(now-lastWall>3_500_000 && origin-anchor>3_500_000){
                // Finish the part of an audio block that preceded a pause.
                SaveBeforeGap(us);
                anchor=origin;
            }
            Interlocked.Exchange(ref position,us);
            Interlocked.Exchange(ref lastWall,now);
        }
    }
    // Snapshot the unfinished block before a long wait overwrites the 32s ring.
    internal void Hold(long now)
    {
        lock(gate){
            if(lastWall>0&&now-lastWall>6_000_000)
                SaveBeforeGap(position+(long)Math.Round(1e6/fps));
        }
    }
    void SaveBeforeGap(long endUs)
    {
        if(audio==null)return;
        long end=(long)Math.Round(endUs*(Rate/1e6));
        for(int i=next;(long)i*frames<end;i++){
            int length=(int)Math.Min(frames,end-(long)i*frames);
            prefixes.TryGetValue(i,out var old);
            if(old.Length>=length)continue;
            byte[] block=audio(anchor,(long)i*frames,length);
            if(old.Length>0)Buffer.BlockCopy(old.Data,0,block,0,4*old.Length);
            prefixes[i]=(block,length);
        }
    }
    internal byte[]? Read(int index)
    {
        if(audio==null)return null;
        lock(gate){
            byte[] block=audio(anchor,(long)index*frames,frames);
            if(prefixes.Remove(index,out var held))
                Buffer.BlockCopy(held.Data,0,block,0,held.Length*4);
            next=index+1;
            return block;
        }
    }
}
