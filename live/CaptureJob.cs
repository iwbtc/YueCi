using System.Runtime.InteropServices;
using System.ComponentModel;
using Microsoft.Win32.SafeHandles;
namespace SpikeCut;

// Close the capture process if the UI is terminated while a game is still running.
sealed class CaptureJob:IDisposable {
 [DllImport("kernel32.dll",SetLastError=true)]static extern SafeFileHandle CreateJobObjectW(IntPtr security,IntPtr name);
 [DllImport("kernel32.dll",SetLastError=true)]static extern bool SetInformationJobObject(SafeFileHandle job,int code,ref Limits limits,int size);
 [DllImport("kernel32.dll",SetLastError=true)]static extern bool AssignProcessToJobObject(SafeFileHandle job,IntPtr process);
 // JOBOBJECT_EXTENDED_LIMIT_INFORMATION on win-x64.
 [StructLayout(LayoutKind.Explicit,Size=144)]struct Limits{[FieldOffset(16)]public uint flags;}
 readonly SafeFileHandle handle=CreateJobObjectW(IntPtr.Zero,IntPtr.Zero);
 public void Track(Process proc){
  var limits=new Limits{flags=0x2000};
  if(handle.IsInvalid||!SetInformationJobObject(handle,9,ref limits,Marshal.SizeOf<Limits>())||!AssignProcessToJobObject(handle,proc.Handle))
   throw new Win32Exception(Marshal.GetLastWin32Error());
 }
 public void Dispose()=>handle.Dispose();
}
