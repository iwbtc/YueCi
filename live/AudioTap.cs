using System.Runtime.InteropServices;
namespace SpikeCut;

// WASAPI process loopback. Never fall back to endpoint capture or a microphone.
[ComImport,Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IOperation { [PreserveSig] int GetActivateResult(out int hr,[MarshalAs(UnmanagedType.IUnknown)]out object client); }
[ComVisible(true),Guid("41D949AB-9862-444A-80F6-C261334DA5EB"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface ICompleted { [PreserveSig] int ActivateCompleted(IOperation op); }
[ComVisible(true),ClassInterface(ClassInterfaceType.None)]
public sealed class Handler:ICompleted {
 internal TaskCompletionSource<object> source=new(TaskCreationOptions.RunContinuationsAsynchronously);
 public int ActivateCompleted(IOperation op){
  try{Marshal.ThrowExceptionForHR(op.GetActivateResult(out var hr,out var result));Marshal.ThrowExceptionForHR(hr);source.TrySetResult(result);}
  catch(Exception e){source.TrySetException(e);}return 0;
 }
}
[StructLayout(LayoutKind.Sequential,Pack=2)]
struct Wave {public short format,channels;public int rate,avg;public short align,bits,extra;}
[ComImport,Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudio {
 void Initialize(int mode,int flags,long duration,long period,ref Wave wave,IntPtr session);
 void GetBufferSize(out int size);void GetStreamLatency(out long delay);void Padding(out int size);void Format();void Mix();void Period();
 void Start();void Stop();void Reset();void SetEventHandle(IntPtr h);
 void GetService(ref Guid id,[MarshalAs(UnmanagedType.IUnknown)]out object obj);
}
[ComImport,Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface ICapture {
 [PreserveSig]int GetBuffer(out IntPtr data,out int frames,out int flags,out long position,out long qpc);
 void ReleaseBuffer(int n);void GetNextPacketSize(out int n);
}
sealed class AudioTap {
 [StructLayout(LayoutKind.Sequential)]struct Blob {public long type;public int length;public IntPtr ptr;}
 [DllImport("Mmdevapi.dll",ExactSpelling=true)]
 static extern int ActivateAudioInterfaceAsync([MarshalAs(UnmanagedType.LPWStr)]string path,ref Guid id,ref Blob options,ICompleted handler,out IOperation op);
 const int Hz=48000;
 readonly byte[] ring=new byte[Hz*4*32]; long written;
 public static long Now=> (long)(Stopwatch.GetTimestamp()*(10_000_000d/Stopwatch.Frequency));
 public TaskCompletionSource Ready=new(TaskCreationOptions.RunContinuationsAsynchronously);
 public byte[] Slice(long anchor,long start,int length){
  var a=new byte[length*4];
  long begin=(long)Math.Round(anchor*(Hz/1e7))+start;
  lock(ring){
   long lo=Math.Max(begin,written-ring.Length/4),hi=Math.Min(written,begin+length);
   while(lo<hi){int offset=(int)(lo%(ring.Length/4)),k=(int)Math.Min(hi-lo,ring.Length/4-offset);
    Buffer.BlockCopy(ring,4*offset,a,(int)(lo-begin)*4,k*4);lo+=k;}
  }
  return a;
 }
 void Write(IntPtr data,int count,long qpc,bool silent){
  long pos=(long)Math.Round(qpc*(Hz/1e7));
  lock(ring){
   if(Math.Abs(pos-written)<480)pos=written;
   if(pos>written){long len=Math.Min(pos-written,ring.Length/4);
    while(len>0){int i=(int)((pos-len)%(ring.Length/4)),n=(int)Math.Min(len,ring.Length/4-i);Array.Clear(ring,4*i,n*4);len-=n;}}
   for(int j=0;j<count;){int offset=(int)((pos+j)%(ring.Length/4)),n=Math.Min(count-j,ring.Length/4-offset);
    if(silent)Array.Clear(ring,4*offset,4*n);else Marshal.Copy(data+j*4,ring,4*offset,4*n);j+=n;}
   written=pos+count;
  }
 }
 public void Record(int pid,CancellationToken ct){
  var blob=new Blob{type=65,length=12,ptr=Marshal.AllocCoTaskMem(12)};
  IAudio? audio=null;ICapture? cap=null;
  try{
   Marshal.Copy(new int[]{1,pid,0},0,blob.ptr,3);
   var h=new Handler();var id=typeof(IAudio).GUID;
   Marshal.ThrowExceptionForHR(ActivateAudioInterfaceAsync(@"VAD\Process_Loopback",ref id,ref blob,h,out var op));
   audio=(IAudio)h.source.Task.WaitAsync(TimeSpan.FromSeconds(4),ct).GetAwaiter().GetResult();
   GC.KeepAlive(op);
   Wave w=new(){format=1,channels=2,rate=Hz,avg=Hz*4,align=4,bits=16};
   audio.Initialize(0,unchecked((int)0x80020000u),2000000,0,ref w,IntPtr.Zero);
   id=typeof(ICapture).GUID;audio.GetService(ref id,out var svc);cap=(ICapture)svc;
   audio.Start();Ready.TrySetResult();
   while(!ct.WaitHandle.WaitOne(15)){
    cap.GetNextPacketSize(out int n);
    while(n>0){
     int hr=cap.GetBuffer(out var p,out int frames,out int flags,out _,out long qpc);
     Marshal.ThrowExceptionForHR(hr);if(frames==0)break;
     try{Write(p,frames,qpc>0&&(flags&4)==0?qpc:Now-frames*10000000L/Hz,(flags&2)!=0);}
     finally{cap.ReleaseBuffer(frames);}
     cap.GetNextPacketSize(out n);
    }
   }
  }catch(Exception e){Ready.TrySetException(e);throw;}
  finally{Marshal.FreeCoTaskMem(blob.ptr);try{audio?.Stop();}catch{}if(cap!=null)Marshal.ReleaseComObject(cap);if(audio!=null)Marshal.ReleaseComObject(audio);}
 }
}
