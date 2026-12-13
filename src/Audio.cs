using System;
using System.IO;
using System.Threading;
using System.Runtime.InteropServices;

[StructLayout(LayoutKind.Sequential, Pack=2)]
public struct WaveFormat {
    public ushort tag, channels;
    public uint rate, bytesPerSec;
    public ushort align, bits, extra;
    public static WaveFormat Pcm(ushort channels, uint rate) {
        return new WaveFormat {tag=1,channels=channels,rate=rate,bytesPerSec=rate*channels*2,align=(ushort)(channels*2),bits=16};
    }
}
[ComImport,Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioClient {
    void Initialize(int mode,uint flags,long duration,long periodicity,ref WaveFormat format,IntPtr session);
    void GetBufferSize(out uint n); void GetStreamLatency(out long n); void GetCurrentPadding(out uint n);
    void IsFormatSupported(); void GetMixFormat(); void GetDevicePeriod();
    void Start(); void Stop(); void Reset(); void SetEventHandle(IntPtr ev);
    void GetService(ref Guid id,[MarshalAs(UnmanagedType.IUnknown)]out object service);
}
[ComImport,Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface ICapture {
    void GetBuffer(out IntPtr data,out uint frames,out uint flags,out ulong pos,out ulong qpc);
    void ReleaseBuffer(uint frames); void GetNextPacketSize(out uint frames);
}
[ComImport,Guid("72A22D78-CDE4-431d-B8CC-843A71199B6D"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IActivation {
    void GetActivateResult(out int hr,[MarshalAs(UnmanagedType.IUnknown)]out object client);
}
[ComVisible(true),Guid("41D949AB-9862-444a-80F6-C261334DA5EB"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface ICompletion { [PreserveSig] int ActivateCompleted(IActivation operation); }
[ComVisible(true),Guid("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IAgile {}
[ComVisible(true),ClassInterface(ClassInterfaceType.None)]
public class Completion : ICompletion, IAgile {
    public ManualResetEvent ready=new ManualResetEvent(false);
    public object client; public int error;
    public int ActivateCompleted(IActivation operation) {
        try { operation.GetActivateResult(out error,out client); }
        catch(Exception ex){error=ex.HResult;} finally {ready.Set();} return 0;
    }
}
public sealed class Loop : IDisposable {
    [StructLayout(LayoutKind.Explicit,Size=24)] struct Variant {
        [FieldOffset(0)]public ushort type;
        [FieldOffset(8)]public int size;
        [FieldOffset(16)]public IntPtr data;
    }
    [DllImport("Mmdevapi.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int ActivateAudioInterfaceAsync(string path,ref Guid iid,ref Variant param,ICompletion callback,out IActivation activation);
    IAudioClient client; ICapture capture;
    public Loop(int pid){
        var cb=new Completion(); var iid=typeof(IAudioClient).GUID;
        var v=new Variant{type=65,size=12,data=Marshal.AllocHGlobal(12)};
        try {
            Marshal.Copy(new int[]{1,pid,0},0,v.data,3);
            IActivation operation;
            Marshal.ThrowExceptionForHR(ActivateAudioInterfaceAsync(@"VAD\Process_Loopback",ref iid,ref v,cb,out operation));
            if(!cb.ready.WaitOne(8000)) throw new TimeoutException("会议声音采集初始化超时");
            Marshal.ThrowExceptionForHR(cb.error);
            GC.KeepAlive(operation);
            client=(IAudioClient)cb.client;
            var fmt=WaveFormat.Pcm(2,44100);
            client.Initialize(0,0x80020000,2000000,0,ref fmt,IntPtr.Zero);
            object svc; iid=typeof(ICapture).GUID; client.GetService(ref iid,out svc);
            capture=(ICapture)svc; client.Start();
        } catch {Dispose();throw;} finally{Marshal.FreeHGlobal(v.data);}
    }
    public byte[] Read(){
        using(var result=new MemoryStream()){
            uint n; capture.GetNextPacketSize(out n);
            while(n>0){
                IntPtr data;uint flags;ulong pos,time;
                capture.GetBuffer(out data,out n,out flags,out pos,out time);
                try{
                    var stereo=new short[n*2];
                    if((flags&2)==0)Marshal.Copy(data,stereo,0,stereo.Length);
                    for(int i=0;i<stereo.Length;i+=2){
                        short s=(short)((stereo[i]+stereo[i+1])/2);
                        result.WriteByte((byte)s);result.WriteByte((byte)(s>>8));
                    }
                }finally{capture.ReleaseBuffer(n);}
                capture.GetNextPacketSize(out n);
            }
            return result.ToArray();
        }
    }
    public void Dispose(){if(client!=null){try{client.Stop();}catch{}}
        if(capture!=null)Marshal.ReleaseComObject(capture);
        if(client!=null)Marshal.ReleaseComObject(client);client=null;capture=null;}
}
public sealed class Mic : IDisposable {
    [StructLayout(LayoutKind.Sequential)] struct Header {public IntPtr data;public int length, recorded; public UIntPtr user;public uint flags,loops; public IntPtr next,reserved;}
    [DllImport("winmm")]static extern int waveInOpen(out IntPtr h,uint id,ref WaveFormat fmt,IntPtr cb,IntPtr inst,int flags);
    [DllImport("winmm")]static extern int waveInPrepareHeader(IntPtr h,IntPtr header,int size);
    [DllImport("winmm")]static extern int waveInAddBuffer(IntPtr h,IntPtr header,int size);
    [DllImport("winmm")]static extern int waveInUnprepareHeader(IntPtr h,IntPtr header,int size);
    [DllImport("winmm")]static extern int waveInStart(IntPtr h);
    [DllImport("winmm")]static extern int waveInReset(IntPtr h);
    [DllImport("winmm")]static extern int waveInClose(IntPtr h);
    IntPtr h; IntPtr[] buffers=new IntPtr[8], headers=new IntPtr[8];int cursor,size=Marshal.SizeOf(typeof(Header));
    static void Check(int e){if(e!=0)throw new IOException("麦克风设备错误 "+e);}
    public Mic(){
        var fmt=WaveFormat.Pcm(1,44100);
        Check(waveInOpen(out h,uint.MaxValue,ref fmt,IntPtr.Zero,IntPtr.Zero,0));
        try{for(int i=0;i<headers.Length;i++){
            buffers[i]=Marshal.AllocHGlobal(8820);headers[i]=Marshal.AllocHGlobal(size);
            Marshal.StructureToPtr(new Header{data=buffers[i],length=8820},headers[i],false);
            Check(waveInPrepareHeader(h,headers[i],size));Check(waveInAddBuffer(h,headers[i],size));
        }Check(waveInStart(h));}catch{Dispose();throw;}
    }
    public byte[] Read(){
        using(var result=new MemoryStream()){
            for(int i=0;i<headers.Length;i++){
                var p=headers[cursor];var header=(Header)Marshal.PtrToStructure(p,typeof(Header));
                if((header.flags&1)==0)break;
                var b=new byte[header.recorded];Marshal.Copy(header.data,b,0,b.Length);result.Write(b,0,b.Length);
                Check(waveInAddBuffer(h,p,size));cursor=(cursor+1)%headers.Length;
            }return result.ToArray();
        }
    }
    public void Dispose(){if(h==IntPtr.Zero)return;waveInReset(h);
        for(int i=0;i<headers.Length;i++){if(headers[i]!=IntPtr.Zero){waveInUnprepareHeader(h,headers[i],size);Marshal.FreeHGlobal(headers[i]);}if(buffers[i]!=IntPtr.Zero)Marshal.FreeHGlobal(buffers[i]);}
        waveInClose(h);h=IntPtr.Zero;}
}
