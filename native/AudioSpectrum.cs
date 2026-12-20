using System;
using System.Runtime.InteropServices;
using System.Threading;

internal sealed class AudioSpectrum : IDisposable {
    const int N=2048, Bands=28;
    readonly object gate=new object();
    readonly float[] levels=new float[Bands];
    readonly double[] samples=new double[N];
    int write,count;volatile bool stop;volatile int status;
    Thread thread;
    public int Status{get{return status;}} // 0 starting, 1 available, 2 unavailable
    public AudioSpectrum():this(true){}
    private AudioSpectrum(bool start){if(!start)return;thread=new Thread(Run);thread.IsBackground=true;thread.SetApartmentState(ApartmentState.MTA);thread.Start();}
    public float[] Snapshot(){lock(gate){return (float[])levels.Clone();}}
    public void Dispose(){stop=true;if(thread!=null&&thread.IsAlive)thread.Join(400);}
    public static bool SelfTest(){
        using(var s=new AudioSpectrum(false)){
            for(int i=0;i<N;i++)s.samples[i]=.35*Math.Sin(2*Math.PI*1000*i/48000);
            s.Calculate(48000);var b=s.Snapshot();int peak=0;for(int i=1;i<b.Length;i++)if(b[i]>b[peak])peak=i;
            return b[peak]>.6&&peak>=12&&peak<=17;
        }
    }
    static void Check(int hr){if(hr<0)Marshal.ThrowExceptionForHR(hr);}
    static void Release(object o){if(o!=null&&Marshal.IsComObject(o))try{Marshal.ReleaseComObject(o);}catch{}}
    void Run(){
        IMMDeviceEnumerator devEnum=null;IMMDevice device=null;IAudioClient audio=null;IAudioCaptureClient capture=null;IntPtr mix=IntPtr.Zero;object raw=null;bool started=false;
        try{
            devEnum=(IMMDeviceEnumerator)new MMDeviceEnumerator();Check(devEnum.GetDefaultAudioEndpoint(0,1,out device));
            Guid iid=typeof(IAudioClient).GUID;Check(device.Activate(ref iid,23,IntPtr.Zero,out raw));audio=(IAudioClient)raw;raw=null;
            Check(audio.GetMixFormat(out mix));
            int tag=Marshal.ReadInt16(mix,0)&0xffff,channels=Marshal.ReadInt16(mix,2)&0xffff,rate=Marshal.ReadInt32(mix,4),align=Marshal.ReadInt16(mix,12)&0xffff,bits=Marshal.ReadInt16(mix,14)&0xffff;
            if(tag==0xfffe)tag=Marshal.ReadInt16(mix,24)&0xffff;
            if(channels<1||channels>32||rate<8000||rate>384000||align<=0||!(tag==3&&bits==32)&&!(tag==1&&(bits==16||bits==24||bits==32)))throw new Exception("Unsupported loopback format");
            Check(audio.Initialize(0,0x20000,1000000,0,mix,IntPtr.Zero));
            iid=typeof(IAudioCaptureClient).GUID;Check(audio.GetService(ref iid,out raw));capture=(IAudioCaptureClient)raw;raw=null;
            Check(audio.Start());started=true;status=1;
            while(!stop){
                uint packet;Check(capture.GetNextPacketSize(out packet));int drained=0;
                while(packet>0&&!stop&&drained++<64){
                    IntPtr data;uint frames,flags;ulong pos,qpc;
                    Check(capture.GetBuffer(out data,out frames,out flags,out pos,out qpc));
                    try {
                        for(uint frame=0;frame<frames;frame++){
                            double v=0;
                            if((flags&2)==0&&data!=IntPtr.Zero){int off=(int)(frame*align);int ccount=Math.Min(channels,2);
                                for(int c=0;c<ccount;c++){IntPtr p=IntPtr.Add(data,off+c*(bits/8));v+=ReadSample(p,tag,bits);}
                                v/=ccount;
                            }
                            if(Double.IsNaN(v)||Double.IsInfinity(v))v=0;
                            samples[write]=v;write=(write+1)%N;if(count<N)count++;
                        }
                    }finally{Check(capture.ReleaseBuffer(frames));}
                    Check(capture.GetNextPacketSize(out packet));
                }
                if(drained>0&&count>=N)Calculate(rate);else Decay();
                Thread.Sleep(38);
            }
        }catch{status=2;}
        finally{
            if(started&&audio!=null)try{audio.Stop();}catch{}
            if(mix!=IntPtr.Zero)Marshal.FreeCoTaskMem(mix);
            Release(raw);Release(capture);Release(audio);Release(device);Release(devEnum);
            lock(gate)Array.Clear(levels,0,levels.Length);
        }
    }
    [StructLayout(LayoutKind.Explicit)] struct FloatBits{[FieldOffset(0)] public int Bits;[FieldOffset(0)] public float Value;}
    static double ReadSample(IntPtr p,int tag,int bits){
        if(tag==3){var v=new FloatBits{Bits=Marshal.ReadInt32(p)};return v.Value;}
        if(bits==16)return Marshal.ReadInt16(p)/32768.0;
        if(bits==24){int i=Marshal.ReadByte(p)|(Marshal.ReadByte(p,1)<<8)|(Marshal.ReadByte(p,2)<<16);if((i&0x800000)!=0)i|=unchecked((int)0xff000000);return i/8388608.0;}
        return Marshal.ReadInt32(p)/2147483648.0;
    }
    void Decay(){lock(gate)for(int i=0;i<Bands;i++)levels[i]*=.76f;}
    void Calculate(int rate){
        var real=new double[N];var imag=new double[N];
        for(int i=0;i<N;i++)real[i]=samples[(write+i)%N]*(.5-.5*Math.Cos(2*Math.PI*i/(N-1)));
        for(int i=1,j=0;i<N;i++){int bit=N>>1;for(; (j&bit)!=0;bit>>=1)j^=bit;j^=bit;if(i<j){double t=real[i];real[i]=real[j];real[j]=t;}}
        for(int len=2;len<=N;len<<=1){
            double angle=-2*Math.PI/len,wr=Math.Cos(angle),wi=Math.Sin(angle);
            for(int start=0;start<N;start+=len){double ur=1,ui=0;for(int j=0;j<len/2;j++){
                int a=start+j,b=a+len/2;double vr=real[b]*ur-imag[b]*ui,vi=real[b]*ui+imag[b]*ur;
                real[b]=real[a]-vr;imag[b]=imag[a]-vi;real[a]+=vr;imag[a]+=vi;double tmp=ur*wr-ui*wi;ui=ur*wi+ui*wr;ur=tmp;
            }}
        }
        lock(gate)for(int band=0;band<Bands;band++){
            double f0=60*Math.Pow(12000.0/60,band/(double)Bands),f1=60*Math.Pow(12000.0/60,(band+1.0)/Bands);
            int lo=Math.Max(1,(int)Math.Floor(f0*N/rate)),hi=Math.Min(N/2-1,Math.Max(lo,(int)Math.Ceiling(f1*N/rate)));
            double peak=0;for(int k=lo;k<=hi;k++)peak=Math.Max(peak,Math.Sqrt(real[k]*real[k]+imag[k]*imag[k])*4/N);
            double db=20*Math.Log10(Math.Max(1e-8,peak));float next=(float)Math.Max(0,Math.Min(1,(db+58)/52));
            levels[band]=next>levels[band]?next:levels[band]*.72f+next*.28f;
        }
    }
    [ComImport,Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    class MMDeviceEnumerator{}
    [ComImport,Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator{
        [PreserveSig]int EnumAudioEndpoints(int flow,int mask,out IntPtr devices);
        [PreserveSig]int GetDefaultAudioEndpoint(int flow,int role,out IMMDevice device);
        [PreserveSig]int GetDevice([MarshalAs(UnmanagedType.LPWStr)]string id,out IMMDevice device);
        [PreserveSig]int RegisterEndpointNotificationCallback(IntPtr callback);
        [PreserveSig]int UnregisterEndpointNotificationCallback(IntPtr callback);
    }
    [ComImport,Guid("D666063F-1587-4E43-81F1-B948E807363F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice{
        [PreserveSig]int Activate(ref Guid iid,uint clsctx,IntPtr activation,[MarshalAs(UnmanagedType.IUnknown)]out object o);
        [PreserveSig]int OpenPropertyStore(int access,out IntPtr store);
        [PreserveSig]int GetId(out IntPtr id);
        [PreserveSig]int GetState(out uint state);
    }
    [ComImport,Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioClient{
        [PreserveSig]int Initialize(int mode,uint flags,long buffer,long period,IntPtr format,IntPtr session);
        [PreserveSig]int GetBufferSize(out uint frames);
        [PreserveSig]int GetStreamLatency(out long latency);
        [PreserveSig]int GetCurrentPadding(out uint frames);
        [PreserveSig]int IsFormatSupported(int mode,IntPtr format,out IntPtr closest);
        [PreserveSig]int GetMixFormat(out IntPtr format);
        [PreserveSig]int GetDevicePeriod(out long normal,out long minimum);
        [PreserveSig]int Start();
        [PreserveSig]int Stop();
        [PreserveSig]int Reset();
        [PreserveSig]int SetEventHandle(IntPtr handle);
        [PreserveSig]int GetService(ref Guid iid,[MarshalAs(UnmanagedType.IUnknown)]out object obj);
    }
    [ComImport,Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioCaptureClient{
        [PreserveSig]int GetBuffer(out IntPtr data,out uint frames,out uint flags,out ulong pos,out ulong qpc);
        [PreserveSig]int ReleaseBuffer(uint frames);
        [PreserveSig]int GetNextPacketSize(out uint frames);
    }
}


