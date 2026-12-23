#nullable enable
using System.Runtime.InteropServices;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using WinRT;

// Optional compositor-output clock. No monitor picker, no pixel readback, no
// permission changes, and only the HWND owned by this very benchmark process.
internal sealed class OwnWindowCadence : IDisposable
{
    private IDirect3DDevice? device;
    private Direct3D11CaptureFramePool? pool;
    private GraphicsCaptureSession? session;
    private GraphicsCaptureItem? item;
    private readonly List<(long Tick,double Stamp)> arrivals=new();
    public static OwnWindowCadence? Open(nint hwnd)
    {
        GetWindowThreadProcessId(hwnd,out uint pid);
        if(hwnd==0 || pid!=Environment.ProcessId || !GraphicsCaptureSession.IsSupported())return null;
        var cap=new OwnWindowCadence();
        try{cap.Start(hwnd);return cap;}catch(Exception e){cap.Dispose();Console.WriteLine("WGC unavailable: "+e.GetType().Name+" "+e.Message);return null;}
    }
    private void Start(nint hwnd)
    {
        nint dev=0,ctx=0,dx=0,win=0,hs=0,factory=0,result=0;
        try{
            Marshal.ThrowExceptionForHR(D3D11CreateDevice(0,1,0,32,0,0,7,out dev,out _,out ctx));
            Guid idxgi=new("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(dev,in idxgi,out dx));
            Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dx,out win));
            device=MarshalInterface<IDirect3DDevice>.FromAbi(win);
            const string name="Windows.Graphics.Capture.GraphicsCaptureItem";
            Marshal.ThrowExceptionForHR(WindowsCreateString(name,name.Length,out hs));
            var interop=new Guid("3628e81b-3cac-4c60-b7f4-23ce0e0c3356");
            Marshal.ThrowExceptionForHR(RoGetActivationFactory(hs,ref interop,out factory));
            var api=(CaptureInterop)Marshal.GetTypedObjectForIUnknown(factory,typeof(CaptureInterop));
            var iid=new Guid("79c3f95b-31f7-4ec2-a464-632ef5d30760");
            Marshal.ThrowExceptionForHR(api.CreateForWindow(hwnd,ref iid,out result));
            item=MarshalInspectable<GraphicsCaptureItem>.FromAbi(result);
            if(item.Size.Width<=0||item.Size.Height<=0||item.Size.Width>2048||item.Size.Height>1536)throw new InvalidOperationException("Unbounded target");
            pool=Direct3D11CaptureFramePool.CreateFreeThreaded(device,DirectXPixelFormat.B8G8R8A8UIntNormalized,2,item.Size);
            pool.FrameArrived+=OnFrame;session=pool.CreateCaptureSession(item);
            session.IsCursorCaptureEnabled=false;session.StartCapture();
        }finally{
            foreach(var value in new[]{result,factory,win,dx,ctx,dev})if(value!=0)Marshal.Release(value);
            if(hs!=0)WindowsDeleteString(hs);
        }
    }
    private void OnFrame(Direct3D11CaptureFramePool sender,object args){
        try{using var frame=sender.TryGetNextFrame();if(frame==null)return;
            lock(arrivals)arrivals.Add((System.Diagnostics.Stopwatch.GetTimestamp(),frame.SystemRelativeTime.TotalMilliseconds));
        }catch(ObjectDisposedException){} catch(COMException){}
    }
    internal List<double> ForPeriod(long start,long end){
        lock(arrivals){
            var points=arrivals.Where(x=>x.Tick>=start&&x.Tick<end).Select(x=>x.Stamp).ToArray();
            return points.Zip(points.Skip(1),(a,b)=>b-a).Where(d=>d>0).ToList();
        }
    }
    public void Dispose(){
        if(pool!=null)pool.FrameArrived-=OnFrame;session?.Dispose();pool?.Dispose();device?.Dispose();session=null;pool=null;device=null;item=null;
    }
    [ComImport,Guid("3628e81b-3cac-4c60-b7f4-23ce0e0c3356"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface CaptureInterop { [PreserveSig]int CreateForWindow(nint window,ref Guid riid,out nint item); }
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(nint hwnd,out uint pid);
    [DllImport("d3d11.dll")]static extern int D3D11CreateDevice(nint adapter,int driver,nint software,uint flags,nint levels,uint count,uint version,out nint device,out uint level,out nint context);
    [DllImport("d3d11.dll")]static extern int CreateDirect3D11DeviceFromDXGIDevice(nint dxgi,out nint device);
    [DllImport("combase.dll",CharSet=CharSet.Unicode)]static extern int WindowsCreateString(string value,int length,out nint hstring);
    [DllImport("combase.dll")]static extern int WindowsDeleteString(nint hstring);
    [DllImport("combase.dll")]static extern int RoGetActivationFactory(nint hstring,ref Guid iid,out nint factory);
}
