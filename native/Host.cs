using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

internal sealed class MediaMessage {
    public string kind { get; set; } public string title { get; set; } public string artist { get; set; }
    public double? elapsed { get; set; } public double? duration { get; set; } public bool playing { get; set; }
    public string data { get; set; } public bool clearArt { get; set; } public string lyric {get;set;}
    public AppLyricLine[] lyrics {get;set;} public double? rate {get;set;}
}

internal static class Program {
    private const string AllowedOrigin = "chrome-extension://hbclbdbgoeejmimfekjemilccheolgon/";
    [DllImport("user32.dll")]static extern bool SetProcessDpiAwarenessContext(IntPtr context);
    [DllImport("shcore.dll")]static extern int SetProcessDpiAwareness(int awareness);
    [DllImport("user32.dll")]static extern bool SetProcessDPIAware();
    static void EnableCrispDpi(){
        // Ask Windows for native pixels rather than letting it bitmap-stretch the window.
        try{if(SetProcessDpiAwarenessContext(new IntPtr(-4)))return;}catch(EntryPointNotFoundException){}catch(DllNotFoundException){}
        try{if(SetProcessDpiAwareness(2)==0)return;}catch(EntryPointNotFoundException){}catch(DllNotFoundException){}
        try{SetProcessDPIAware();}catch{}
    }
    [STAThread] private static void Main(string[] args) {
        EnableCrispDpi();
        Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
        if (args.Length >= 2 && args[0] == "--preview") {
            using (Overlay form = new Overlay(null,args.Length>=3?args[2]:"Compact")) {
                double previewScale=1;int previewDpi=96;
                if(args.Length>=4)Double.TryParse(args[3],System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out previewScale);
                if(args.Length>=5)Int32.TryParse(args[4],out previewDpi);
                form.ConfigurePreview(previewScale,previewDpi);
                form.SetState(new MediaMessage {kind="state",title="Night Drive",artist="Sample Artist",elapsed=44,duration=127,playing=true,lyric=args.Length>=6?args[5]:"City lights are fading into blue"});
                form.SetPreviewArt();
                using(Bitmap bmp=new Bitmap(form.ClientSize.Width,form.ClientSize.Height,System.Drawing.Imaging.PixelFormat.Format24bppRgb))using(Graphics g=Graphics.FromImage(bmp)){
                    form.PaintCard(g);bmp.Save(args[1],System.Drawing.Imaging.ImageFormat.Png);
                }
            }
            return;
        }
        if (args.Length == 1 && args[0] == "--selftest") {
            try{
                byte[] framed=Wire.Frame(new {kind="ready"});using(MemoryStream stream=new MemoryStream(framed)){
                    MediaMessage msg=Wire.Read(stream);if(msg==null||msg.kind!="ready")throw new Exception();
                }
                var lines=new[]{new AppLyricLine{time=.0,end=.12,text="First"},new AppLyricLine{time=.28,end=1.2,text="Second"}};
                var l=new AppLyricsTimeline(lines);
                if(l.Count!=2||l.At(.05)!="First"||l.At(.2)!="♪"||l.At(.4)!="Second")throw new Exception();
                using(var overlay=new Overlay(null,"Expanded")){
                    overlay.SetState(new MediaMessage{title="Fixture",artist="Artist",elapsed=0,duration=2,playing=true,rate=1,lyrics=lines});
                    Thread.Sleep(400); // no browser messages: the Windows clock must advance lyrics itself
                    if(overlay.LyricNow()!="Second")throw new Exception();
                    overlay.SetState(new MediaMessage{title="Fixture",artist="Artist",elapsed=.05,duration=2,playing=false});
                    Thread.Sleep(200);if(overlay.LyricNow()!="First")throw new Exception();
                    overlay.SetState(new MediaMessage{title="New fixture",artist="Artist",elapsed=.4,duration=2,playing=false,lyric="New line"});
                    if(overlay.LyricNow()!="New line")throw new Exception();
                }
                var prefs=new Preferences{Mode="invalid",Scale=0,Opacity=2};prefs.Validate();if(prefs.Mode!="Compact"||prefs.Scale!=1||prefs.Opacity!=1||!prefs.LiveSpectrum)throw new Exception();
                string file=Path.Combine(Path.GetTempPath(),"bit-chord-pref-test-"+Guid.NewGuid().ToString("N")+".json");
                try{
                    prefs.Mode="Expanded";prefs.Scale=1.35;prefs.Opacity=.75;prefs.HasPosition=true;prefs.X=120;prefs.Y=40;prefs.Theme="Ice";prefs.ClickThrough=true;prefs.LiveSpectrum=false;prefs.SaveTo(file);
                    var loaded=Preferences.LoadFrom(file);
                    if(loaded.Mode!="Expanded"||loaded.Scale!=1.35||loaded.Opacity!=.75||!loaded.HasPosition||loaded.X!=120||loaded.Y!=40||!loaded.ClickThrough||loaded.Theme!="Ice"||loaded.LiveSpectrum)throw new Exception();
                    // Old preferences with a removed lyrics-file property migrate without affecting other settings.
                    File.WriteAllText(file,"{\"Mode\":\"Expanded\",\"Lyrics\":{\"old\":\"unused\"}}");
                    var migrated=Preferences.LoadFrom(file);if(migrated.Mode!="Expanded"||!migrated.LiveSpectrum)throw new Exception();
                    migrated.SaveTo(file);if(File.ReadAllText(file).Contains("\"Lyrics\"")||!Preferences.LoadFrom(file).LiveSpectrum)throw new Exception();
                }finally{if(File.Exists(file))File.Delete(file);}
                if(!AudioSpectrum.SelfTest())throw new Exception();
            }catch{Environment.ExitCode=1;}
            return;
        }
        if (args.Length == 0 || args[0].TrimEnd('/') != AllowedOrigin.TrimEnd('/')) return;
        using (Overlay form = new Overlay(new Wire(Console.OpenStandardInput(),Console.OpenStandardOutput()),null,args.Length>1&&args[1]=="--test-session")) { Application.Run(form); }
    }
}
internal sealed class Wire {
    private readonly Stream input, output;
    private readonly object sendLock=new object();
    public Wire(Stream i,Stream o){input=i;output=o;}
    public static byte[] Frame(object message){
        string json=new JavaScriptSerializer().Serialize(message);byte[] data=Encoding.UTF8.GetBytes(json);byte[] bytes=new byte[data.Length+4];
        byte[] size=BitConverter.GetBytes(data.Length);Buffer.BlockCopy(size,0,bytes,0,4);Buffer.BlockCopy(data,0,bytes,4,data.Length);return bytes;
    }
    private static bool Exact(Stream s, byte[] b, int n){int at=0;while(at<n){int r=s.Read(b,at,n-at);if(r<=0)return false;at+=r;}return true;}
    public static MediaMessage Read(Stream s){
        byte[] size=new byte[4];if(!Exact(s,size,4))return null;int n=BitConverter.ToInt32(size,0);if(n<=0||n>1024*1024)throw new InvalidDataException("Invalid native message size");
        byte[] data=new byte[n];if(!Exact(s,data,n))return null;return new JavaScriptSerializer { MaxJsonLength=1024*1024 }.Deserialize<MediaMessage>(Encoding.UTF8.GetString(data));
    }
    public MediaMessage Read(){return Read(input);}
    public void Send(object obj){lock(sendLock){try{byte[] b=Frame(obj);output.Write(b,0,b.Length);output.Flush();}catch(IOException){}}}
}


internal sealed class Overlay : Form {
    readonly Wire wire;readonly Preferences prefs;readonly bool preview,ephemeral;
    string title="Waiting for music",artist="Start a track in BitChord",track="",siteLyric="";
    double? anchorElapsed,duration;long anchorTick=Stopwatch.GetTimestamp();double playbackRate=1;
    bool playing,haveState,hover,dragging,manualHidden,forceVisible,isReady,closed;
    Point dragAnchor,windowAnchor;
    Bitmap artwork;AppLyricsTimeline timeline;AudioSpectrum spectrum;
    readonly System.Windows.Forms.Timer timer;
    readonly List<Action> menuRefresh=new List<Action>();
    Font titleFont,artistFont,timeFont,lyricFont,lyricMediumFont,lyricSmallFont;
    string lyricLayoutText,lyricDisplayText;Size lyricLayoutSize;Font lyricDisplayFont;int lyricDisplayHeight;
    int displayDpi=96;
    double EffectiveScale{get{return prefs.Scale*displayDpi/96.0;}}
    [DllImport("user32.dll")]static extern uint GetDpiForWindow(IntPtr hwnd);
    [StructLayout(LayoutKind.Sequential)]struct DpiRect{public int Left,Top,Right,Bottom;}
    void DisposeFonts(){if(titleFont!=null)titleFont.Dispose();if(artistFont!=null)artistFont.Dispose();if(timeFont!=null)timeFont.Dispose();if(lyricFont!=null)lyricFont.Dispose();if(lyricMediumFont!=null)lyricMediumFont.Dispose();if(lyricSmallFont!=null)lyricSmallFont.Dispose();lyricLayoutText=null;}
    Font NativeFont(float pixels,FontStyle style){return new Font("Segoe UI",(float)Math.Max(1,Math.Round(pixels*EffectiveScale)),style,GraphicsUnit.Pixel);}
    void UpdateFonts(){DisposeFonts();titleFont=NativeFont(14f,FontStyle.Bold);artistFont=NativeFont(12f,FontStyle.Regular);timeFont=NativeFont(10f,FontStyle.Regular);lyricFont=NativeFont(18f,FontStyle.Bold);lyricMediumFont=NativeFont(16f,FontStyle.Bold);lyricSmallFont=NativeFont(14f,FontStyle.Bold);}
    public void ConfigurePreview(double scale,int dpi){if(!preview)return;prefs.Scale=scale;prefs.Validate();displayDpi=dpi>=96&&dpi<=384?dpi:96;ApplySize();}
    void SyncMonitorDpi(){
        if(preview||!IsHandleCreated)return;
        int dpi=96;
        try{dpi=(int)GetDpiForWindow(Handle);}catch(EntryPointNotFoundException){using(var g=CreateGraphics())dpi=(int)Math.Round(g.DpiX);}
        if(dpi>=96&&dpi<=384&&dpi!=displayDpi){displayDpi=dpi;ApplySize();ClampPosition();Invalidate();}
    }
    readonly int[] ticks={6,11,8,14,18,9,16,12,20,9,14,17,8,13,18,10,16,6,14,19,9,12,7,13,16,8,12,7};
    Color album=Color.FromArgb(211,159,112);
    Size logical;Rectangle prevBox,playBox,nextBox,seekBox;
    const int WM_HOTKEY=0x0312,WM_NCHITTEST=0x84,HTTRANSPARENT=-1,GWL_EXSTYLE=-20;
    const int Transparent=0x20,Layered=0x80000;
    [DllImport("user32.dll",SetLastError=true)]static extern bool RegisterHotKey(IntPtr hwnd,int id,uint modifiers,uint key);
    [DllImport("user32.dll")]static extern bool UnregisterHotKey(IntPtr hwnd,int id);
    [DllImport("user32.dll",EntryPoint="GetWindowLongW")]static extern int GetWindowLong(IntPtr hwnd,int index);
    [DllImport("user32.dll",EntryPoint="SetWindowLongW")]static extern int SetWindowLong(IntPtr hwnd,int index,int value);
    [DllImport("user32.dll")]static extern bool SetLayeredWindowAttributes(IntPtr hwnd,uint key,byte alpha,uint flags);
    [DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int cx,int cy,uint flags);

    public Overlay(Wire w,string mode,bool testSession=false){
        wire=w;preview=w==null;ephemeral=preview||testSession;prefs=ephemeral?new Preferences():Preferences.Load();if(mode!=null)prefs.Mode=mode;prefs.Validate();
        FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;TopMost=true;DoubleBuffered=true;AutoScaleMode=AutoScaleMode.None;
        StartPosition=FormStartPosition.Manual;Text="BitChord frameless mini player";BackColor=Color.FromArgb(23,24,27);
        ApplySize(); Rectangle a=Screen.PrimaryScreen.WorkingArea;
        Location=prefs.HasPosition?new Point(prefs.X,prefs.Y):new Point(a.Left+14,a.Top+14);ClampPosition();
        ContextMenuStrip=MakeMenu();Opacity=prefs.Opacity;
        timer=new System.Windows.Forms.Timer{Interval=50};
        timer.Tick+=delegate{
            if(closed)return;
            bool h=Visible&&!prefs.ClickThrough&&ClientRectangle.Contains(PointToClient(Cursor.Position));bool changed=h!=hover;hover=h;
            if(Visible&&(playing||changed||spectrum!=null))Invalidate();
        };
        Shown+=delegate{SyncMonitorDpi();isReady=true;UpdateWindowStyle();timer.Start();if(wire!=null){wire.Send(new{kind="ready"});NotifyLyricsMode();Thread t=new Thread(ReadMessages);t.IsBackground=true;t.Start();}};
        FormClosed+=delegate{closed=true;timer.Stop();Save();StopSpectrum();if(wire!=null)wire.Send(new{kind="closed"});};
        Disposed+=delegate{StopSpectrum();if(artwork!=null)artwork.Dispose();DisposeFonts();};
    }
    protected override bool ShowWithoutActivation{get{return true;}}
    protected override CreateParams CreateParams{get{CreateParams cp=base.CreateParams;cp.ExStyle|=0x80;return cp;}}
    protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);if(!ephemeral){RegisterHotKey(Handle,200,0x4000|0x0002|0x0001,(uint)Keys.O);RegisterHotKey(Handle,201,0x4000|0x0002|0x0001,(uint)Keys.I);}}
    protected override void OnHandleDestroyed(EventArgs e){if(!ephemeral&&IsHandleCreated){UnregisterHotKey(Handle,200);UnregisterHotKey(Handle,201);}base.OnHandleDestroyed(e);}
    protected override void WndProc(ref Message m){
        if(m.Msg==0x02E0&&!preview&&prefs!=null){
            int dpi=(int)(m.WParam.ToInt64()&0xffff);
            if(dpi>=96&&dpi<=384&&dpi!=displayDpi){
                DpiRect suggested=(DpiRect)Marshal.PtrToStructure(m.LParam,typeof(DpiRect));
                displayDpi=dpi;ApplySize();Location=new Point(suggested.Left,suggested.Top);
                if(dragging){dragAnchor=Cursor.Position;windowAnchor=Location;}else ClampPosition();
                Invalidate();
            }
            return;
        }
        if(m.Msg==WM_HOTKEY){if(m.WParam.ToInt32()==200)ToggleVisibility();else if(m.WParam.ToInt32()==201){Reveal();SetClickThrough(!prefs.ClickThrough);}return;}
        // Layered+transparent handles cross-application click-through; hit test is a fallback.
        if(m.Msg==WM_NCHITTEST&&prefs!=null&&prefs.ClickThrough){m.Result=new IntPtr(HTTRANSPARENT);return;}
        base.WndProc(ref m);
    }
    void Save(){if(ephemeral)return;prefs.HasPosition=true;prefs.X=Location.X;prefs.Y=Location.Y;prefs.Save();}
    void ClampPosition(){
        Rectangle window=new Rectangle(Location,Size);Rectangle area=Screen.FromRectangle(window).WorkingArea;
        int x=Math.Max(area.Left,Math.Min(area.Right-Width,Left)),y=Math.Max(area.Top,Math.Min(area.Bottom-Height,Top));Location=new Point(x,y);
    }
    void ApplySize(){
        logical=prefs.Mode=="Minimal"?new Size(270,40):prefs.Mode=="Expanded"?new Size(350,141):new Size(292,76);
        UpdateFonts();ClientSize=new Size((int)Math.Round(logical.Width*EffectiveScale),(int)Math.Round(logical.Height*EffectiveScale));
        using(GraphicsPath p=Rounded(new Rectangle(0,0,Width,Height),8f*(float)EffectiveScale)){
            Region old=Region;Region=new Region(p);if(old!=null)old.Dispose();
        }
        if(prefs.Mode=="Compact"){prevBox=new Rectangle(163,44,24,23);playBox=new Rectangle(187,44,24,23);nextBox=new Rectangle(211,44,24,23);}
        else if(prefs.Mode=="Expanded"){prevBox=new Rectangle(252,42,28,26);playBox=new Rectangle(280,42,28,26);nextBox=new Rectangle(308,42,28,26);}
        else {prevBox=new Rectangle(181,6,25,29);playBox=new Rectangle(206,6,25,29);nextBox=new Rectangle(231,6,25,29);}
        seekBox=new Rectangle(0,logical.Height-6,logical.Width,6);
    }
    void UpdateWindowStyle(){
        if(preview||!IsHandleCreated)return;
        Opacity=prefs.Opacity;
        int style=GetWindowLong(Handle,GWL_EXSTYLE);
        if(prefs.ClickThrough)style|=Transparent|Layered;
        else {style&=~Transparent;if(prefs.Opacity>=1)style&=~Layered;else style|=Layered;}
        SetWindowLong(Handle,GWL_EXSTYLE,style);
        if((style&Layered)!=0)SetLayeredWindowAttributes(Handle,0,(byte)Math.Round(prefs.Opacity*255),2);
        SetWindowPos(Handle,IntPtr.Zero,0,0,0,0,0x0001|0x0002|0x0004|0x0010|0x0020);
    }
    void SetClickThrough(bool on){prefs.ClickThrough=on;hover=false;UpdateWindowStyle();Save();Invalidate();}
    void ToggleVisibility(){
        if(Visible){manualHidden=true;forceVisible=false;}
        else{manualHidden=false;forceVisible=true;}
        UpdateVisibility();
    }
    void Reveal(){manualHidden=false;forceVisible=true;UpdateVisibility();}
    void Recover(){Reveal();SetClickThrough(false);}
    void UpdateVisibility(){
        if(!isReady||preview||closed)return;
        bool hide=manualHidden||(prefs.HidePaused&&haveState&&!playing&&!forceVisible);
        if(hide&&Visible)Hide();else if(!hide&&!Visible){Show();UpdateWindowStyle();}
        UpdateSpectrum();
    }
    void StopSpectrum(){var old=spectrum;spectrum=null;if(old!=null)old.Dispose();}
    void UpdateSpectrum(){
        if(prefs.LiveSpectrum&&prefs.Mode!="Minimal"&&playing&&Visible&&!ephemeral&&!closed){if(spectrum==null)spectrum=new AudioSpectrum();}
        else StopSpectrum();
    }
    ContextMenuStrip MakeMenu(){
        var menu=new ContextMenuStrip();
        var mode=new ToolStripMenuItem("Display mode");foreach(string name in new[]{"Compact","Minimal","Expanded"}){string v=name;Choice(mode.DropDownItems,v,()=>prefs.Mode==v,()=>{prefs.Mode=v;ApplySize();ClampPosition();Save();UpdateSpectrum();NotifyLyricsMode();Invalidate();});}menu.Items.Add(mode);
        var theme=new ToolStripMenuItem("Theme");foreach(string name in new[]{"Album","Classic","Midnight","Amber","Ice"}){string v=name;Choice(theme.DropDownItems,v,()=>prefs.Theme==v,()=>{prefs.Theme=v;Save();Invalidate();});}menu.Items.Add(theme);
        var size=new ToolStripMenuItem("Size");foreach(double n in new[]{.85,1,1.15,1.35,1.6}){double v=n;Choice(size.DropDownItems,Math.Round(v*100)+"%",()=>Math.Abs(prefs.Scale-v)<.001,()=>{prefs.Scale=v;ApplySize();ClampPosition();Save();Invalidate();});}menu.Items.Add(size);
        var opacity=new ToolStripMenuItem("Opacity");foreach(double n in new[]{1,.9,.75,.6,.45}){double v=n;Choice(opacity.DropDownItems,Math.Round(v*100)+"%",()=>Math.Abs(prefs.Opacity-v)<.001,()=>{prefs.Opacity=v;UpdateWindowStyle();Save();});}menu.Items.Add(opacity);
        menu.Items.Add(new ToolStripSeparator());
        Choice(menu.Items,"Click-through (Ctrl+Alt+I)",()=>prefs.ClickThrough,()=>SetClickThrough(!prefs.ClickThrough));
        Choice(menu.Items,"Hide when paused",()=>prefs.HidePaused,()=>{prefs.HidePaused=!prefs.HidePaused;forceVisible=false;Save();UpdateVisibility();});
        var liveItem=Choice(menu.Items,"Live audio spectrum (system output)",()=>prefs.LiveSpectrum,()=>{
            if(!prefs.LiveSpectrum&&MessageBox.Show(this,"Show a real-time spectrum of audio on the default Windows output, including other apps? Audio is processed only in memory and is not saved or sent anywhere.","Live audio spectrum",MessageBoxButtons.YesNo,MessageBoxIcon.Information)!=DialogResult.Yes)return;
            prefs.LiveSpectrum=!prefs.LiveSpectrum;Save();UpdateSpectrum();Invalidate();
        });
        menuRefresh.Add(delegate{liveItem.Text=spectrum!=null&&spectrum.Status==2?"Live spectrum unavailable (progress bars instead)":"Live audio spectrum (system output)";});
        Choice(menu.Items,"Show BitChord lyrics (Expanded)",()=>prefs.ShowLyrics,()=>{prefs.ShowLyrics=!prefs.ShowLyrics;Save();NotifyLyricsMode();Invalidate();});
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Hide (Ctrl+Alt+O)",null,delegate{ToggleVisibility();});
        menu.Items.Add("Reset position",null,delegate{Rectangle r=Screen.PrimaryScreen.WorkingArea;Location=new Point(r.Left+14,r.Top+14);Save();});
        menu.Items.Add("Close mini player",null,delegate{Close();});
        menu.Opening+=delegate{foreach(Action f in menuRefresh)f();};
        return menu;
    }
    ToolStripMenuItem Choice(ToolStripItemCollection items,string text,Func<bool> check,Action action){
        var item=new ToolStripMenuItem(text);item.Click+=delegate{action();};items.Add(item);menuRefresh.Add(delegate{item.Checked=check();});return item;
    }
    void NotifyLyricsMode(){if(wire!=null)wire.Send(new{kind="command",action="lyricsmode",enabled=prefs.ShowLyrics&&prefs.Mode=="Expanded"});}
    double? PositionNow(){
        if(!anchorElapsed.HasValue)return null;double elapsed=anchorElapsed.Value+(playing?(Stopwatch.GetTimestamp()-anchorTick)/(double)Stopwatch.Frequency*playbackRate:0);
        return Math.Max(0,duration.HasValue&&duration.Value>0?Math.Min(duration.Value,elapsed):elapsed);
    }
    public void SetState(MediaMessage s){
        string newTitle=String.IsNullOrEmpty(s.title)?"Waiting for music":s.title,newArtist=s.artist??"";
        string newTrack=newTitle+"\u0000"+newArtist;
        bool changed=newTrack!=track;bool playChanged=playing!=s.playing;
        double? old=PositionNow();
        if(changed){title=newTitle;artist=newArtist;track=newTrack;timeline=null;}
        if(s.lyrics!=null){var candidate=new AppLyricsTimeline(s.lyrics);if(candidate.Count>0)timeline=candidate;}
        haveState=newTitle!="Waiting for music";siteLyric=s.lyric??"";
        duration=s.duration??(changed?null:duration);playing=s.playing;
        if(s.elapsed.HasValue&&old.HasValue&&!changed&&!playChanged&&playing&&Math.Abs(s.elapsed.Value-old.Value)<.8)anchorElapsed=old.Value*.65+s.elapsed.Value*.35;
        else anchorElapsed=s.elapsed??(changed?null:old);
        anchorTick=Stopwatch.GetTimestamp();playbackRate=s.rate.HasValue&&s.rate.Value>0&&s.rate.Value<=4?s.rate.Value:1;
        if(s.clearArt&&artwork!=null){artwork.Dispose();artwork=null;album=Color.FromArgb(211,159,112);}
        if(playChanged)forceVisible=false;
        if(isReady)UpdateVisibility();Invalidate();
    }
    internal string LyricNow(){double? now=PositionNow();return timeline!=null&&now.HasValue?timeline.At(now.Value):siteLyric;}
    void ReadMessages(){
        try{while(true){
            MediaMessage s=wire.Read();if(s==null)break;
            if(s.kind=="state")BeginInvoke((Action)(()=>SetState(s)));
            else if(s.kind=="reveal")BeginInvoke((Action)(()=>Recover()));
            else if(s.kind=="togglevisibility")BeginInvoke((Action)(()=>ToggleVisibility()));
            else if(s.kind=="art"){
                try{byte[] bytes=Convert.FromBase64String(s.data??"");if(bytes.Length>512000)continue;Bitmap img;
                    using(MemoryStream ms=new MemoryStream(bytes))using(Image source=Image.FromStream(ms,true,true)){if(source.Width>2048||source.Height>2048)continue;img=new Bitmap(source);}
                    if(IsDisposed){img.Dispose();break;}BeginInvoke((Action)(()=>{if(artwork!=null)artwork.Dispose();artwork=img;album=ExtractColor(img);Invalidate();}));
                }catch{}
            }else if(s.kind=="close")break;
        }}catch{}finally{try{if(!IsDisposed)BeginInvoke((Action)(()=>Close()));}catch{}}
    }
    static Color ExtractColor(Bitmap img){
        using(var small=new Bitmap(img,24,24)){
            // Favor saturated, mid-lightness pixels rather than white text or black borders.
            double sr=0,sg=0,sb=0,total=0;
            for(int y=0;y<small.Height;y++)for(int x=0;x<small.Width;x++){Color c=small.GetPixel(x,y);double sat=c.GetSaturation(),light=c.GetBrightness();
                double w=c.A/255.0*(.1+sat*sat*3)*Math.Max(.05,1-Math.Abs(light-.5)*1.8);
                sr+=c.R*w;sg+=c.G*w;sb+=c.B*w;total+=w;
            }
            if(total<.01)return Color.FromArgb(211,159,112);
            Color color=Color.FromArgb((int)(sr/total),(int)(sg/total),(int)(sb/total));
            return Mix(color,Color.White,color.GetBrightness()<.42?.38:.18);
        }
    }
    static Color Mix(Color a,Color b,double t){return Color.FromArgb((int)(a.R+(b.R-a.R)*t),(int)(a.G+(b.G-a.G)*t),(int)(a.B+(b.B-a.B)*t));}
    Color Accent(){if(prefs.Theme=="Classic")return Color.FromArgb(138,201,180);if(prefs.Theme=="Midnight")return Color.FromArgb(173,173,220);if(prefs.Theme=="Amber")return Color.FromArgb(242,175,92);if(prefs.Theme=="Ice")return Color.FromArgb(116,215,231);return album;}
    static GraphicsPath Rounded(RectangleF r,float radius){
        var p=new GraphicsPath();float n=Math.Min(radius*2,Math.Min(r.Width,r.Height));if(n<.5f){p.AddRectangle(r);return p;}
        p.AddArc(r.Left,r.Top,n,n,180,90);p.AddArc(r.Right-n,r.Top,n,n,270,90);p.AddArc(r.Right-n,r.Bottom-n,n,n,0,90);p.AddArc(r.Left,r.Bottom-n,n,n,90,90);p.CloseFigure();return p;
    }
    static string Clock(double? d){
        if(!d.HasValue||Double.IsNaN(d.Value)||Double.IsInfinity(d.Value)||d.Value<0)return "--:--";
        TimeSpan t=TimeSpan.FromSeconds(Math.Min(d.Value,999999));return t.TotalHours>=1?((int)t.TotalHours)+":"+t.Minutes.ToString("00")+":"+t.Seconds.ToString("00"):((int)t.TotalMinutes)+":"+t.Seconds.ToString("00");
    }
    Rectangle PixelRect(RectangleF r){
        // Snap both sides to actual device-pixel boundaries, not stretched logical coordinates.
        return Rectangle.FromLTRB((int)Math.Round(r.Left*EffectiveScale),(int)Math.Round(r.Top*EffectiveScale),(int)Math.Round(r.Right*EffectiveScale),(int)Math.Round(r.Bottom*EffectiveScale));
    }
    void TextAt(Graphics g,string s,Font f,RectangleF r,Color c,StringAlignment align=StringAlignment.Near){
        GraphicsState saved=g.Save();
        try{
            g.ResetTransform();
            g.TextRenderingHint=prefs.Opacity>=.999?TextRenderingHint.ClearTypeGridFit:TextRenderingHint.AntiAliasGridFit;
            TextFormatFlags flags=TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding;
            if(align==StringAlignment.Center)flags|=TextFormatFlags.HorizontalCenter;
            else if(align==StringAlignment.Far)flags|=TextFormatFlags.Right;
            TextRenderer.DrawText(g,s??"",f,PixelRect(r),c,flags);
        }finally{g.Restore(saved);}
    }
    const TextFormatFlags LyricFlags=TextFormatFlags.WordBreak|TextFormatFlags.TextBoxControl|TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding|TextFormatFlags.HorizontalCenter;
    Size MeasureLyric(Graphics g,string text,Font font,int width){return TextRenderer.MeasureText(g,text,font,new Size(width,4096),LyricFlags);}
    void FitLyric(Graphics g,string text,Size bounds){
        if(lyricLayoutText==text&&lyricLayoutSize==bounds)return;
        lyricLayoutText=text;lyricLayoutSize=bounds;lyricDisplayText=text;lyricDisplayFont=lyricSmallFont;
        foreach(Font font in new[]{lyricFont,lyricMediumFont,lyricSmallFont}){
            Size measured=MeasureLyric(g,text,font,bounds.Width);
            if(measured.Height<=bounds.Height&&measured.Width<=bounds.Width){lyricDisplayFont=font;lyricDisplayHeight=measured.Height;return;}
        }
        // Exceptionally long lines are shortened at Unicode text-element boundaries,
        // not clipped through the middle of a glyph or allowed to overlap the progress strip.
        int[] elements=System.Globalization.StringInfo.ParseCombiningCharacters(text);
        int lo=0,hi=elements.Length-1;string best="…";
        while(lo<=hi){int mid=(lo+hi)/2;string candidate=text.Substring(0,elements[mid]).TrimEnd()+"…";Size size=MeasureLyric(g,candidate,lyricDisplayFont,bounds.Width);
            if(size.Height<=bounds.Height&&size.Width<=bounds.Width){best=candidate;lo=mid+1;}else hi=mid-1;}
        lyricDisplayText=best;lyricDisplayHeight=MeasureLyric(g,best,lyricDisplayFont,bounds.Width).Height;
    }
    void LyricAt(Graphics g,string s,RectangleF r,Color c){
        GraphicsState saved=g.Save();
        try{
            g.ResetTransform();g.TextRenderingHint=prefs.Opacity>=.999?TextRenderingHint.ClearTypeGridFit:TextRenderingHint.AntiAliasGridFit;
            Rectangle bounds=PixelRect(r);FitLyric(g,s??"",bounds.Size);
            Rectangle textBox=new Rectangle(bounds.X,bounds.Y+Math.Max(0,(bounds.Height-lyricDisplayHeight)/2),bounds.Width,Math.Min(bounds.Height,lyricDisplayHeight));
            g.SetClip(bounds,CombineMode.Intersect);
            TextRenderer.DrawText(g,lyricDisplayText,lyricDisplayFont,textBox,c,LyricFlags|TextFormatFlags.PreserveGraphicsClipping);
        }finally{g.Restore(saved);}
    }
    void PaintArt(Graphics g,Rectangle box,Color accent){
        using(GraphicsPath path=Rounded(box,5)){GraphicsState save=g.Save();g.SetClip(path);
            using(var b=new SolidBrush(Mix(Color.FromArgb(38,39,43),accent,.12)))g.FillRectangle(b,box);
            if(artwork!=null){float z=Math.Max((float)box.Width/artwork.Width,(float)box.Height/artwork.Height),w=artwork.Width*z,h=artwork.Height*z;g.DrawImage(artwork,box.X+(box.Width-w)/2,box.Y+(box.Height-h)/2,w,h);}
            else using(var pen=new Pen(accent,2)){float cx=box.X+box.Width*.52f,cy=box.Y+box.Height*.47f;g.DrawLine(pen,cx+4,cy-10,cx+4,cy+7);g.DrawLine(pen,cx+4,cy-10,cx+11,cy-8);using(var b=new SolidBrush(accent))g.FillEllipse(b,cx-7,cy+2,12,8);}
            g.Restore(save);
        }
    }
    public void SetPreviewArt(){
        if(artwork!=null)artwork.Dispose();
        artwork=new Bitmap(128,128);
        using(Graphics g=Graphics.FromImage(artwork))using(var b=new LinearGradientBrush(new Rectangle(0,0,128,128),Color.FromArgb(39,30,57),Color.FromArgb(227,126,81),45f)){
            g.FillRectangle(b,0,0,128,128);using(var s=new SolidBrush(Color.FromArgb(220,239,185,128)))g.FillEllipse(s,37,23,59,59);
            using(var s=new SolidBrush(Color.FromArgb(30,34,50)))g.FillPolygon(s,new[]{new Point(0,90),new Point(45,58),new Point(85,89),new Point(128,52),new Point(128,128),new Point(0,128)});
        }album=ExtractColor(artwork);
    }
    void DrawControls(Graphics g,Color accent,bool panel){
        if(panel){Rectangle bg=Rectangle.Union(prevBox,nextBox);using(var p=Rounded(bg,5))using(var b=new SolidBrush(Color.FromArgb(38,39,43)))g.FillPath(b,p);}
        DrawIcon(g,prevBox,"prev",Color.FromArgb(235,234,231));DrawIcon(g,playBox,playing?"pause":"play",accent);DrawIcon(g,nextBox,"next",Color.FromArgb(235,234,231));
    }
    static void DrawIcon(Graphics g,Rectangle box,string type,Color c){
        float x=box.X+box.Width/2f,y=box.Y+box.Height/2f;
        using(var b=new SolidBrush(c)){
            if(type=="pause"){g.FillRectangle(b,x-4,y-5,3,10);g.FillRectangle(b,x+1,y-5,3,10);}
            else if(type=="play")g.FillPolygon(b,new[]{new PointF(x-4,y-6),new PointF(x-4,y+6),new PointF(x+6,y)});
            else if(type=="next"){g.FillPolygon(b,new[]{new PointF(x-6,y-5),new PointF(x-6,y+5),new PointF(x+2,y)});g.FillRectangle(b,x+3,y-5,2,10);}
            else {g.FillPolygon(b,new[]{new PointF(x+6,y-5),new PointF(x+6,y+5),new PointF(x-2,y)});g.FillRectangle(b,x-5,y-5,2,10);}
        }
    }
    void PaintWave(Graphics g,Rectangle area,double ratio,Color accent){
        float[] bands=spectrum!=null&&spectrum.Status==1?spectrum.Snapshot():null;
        float space=area.Width/(float)ticks.Length;
        for(int i=0;i<ticks.Length;i++){
            float h=bands!=null?2+bands[i]*(area.Height-2):Math.Min(area.Height,ticks[i]);
            float bar=Math.Max(1.5f,Math.Min(3,space*.46f));var r=new RectangleF(area.Left+i*space+(space-bar)/2,area.Top+(area.Height-h)/2,bar,h);
            Color color=bands!=null?Mix(accent,Color.White,bands[i]*.2):((i+.5)/ticks.Length<=ratio?accent:Mix(Color.FromArgb(52,52,55),accent,.14));
            using(var p=Rounded(r,bar/2))using(var b=new SolidBrush(color))g.FillPath(b,p);
        }
    }
    internal void PaintCard(Graphics g){
        GraphicsState saved=g.Save();g.ScaleTransform((float)EffectiveScale,(float)EffectiveScale);g.SmoothingMode=SmoothingMode.AntiAlias;g.InterpolationMode=InterpolationMode.HighQualityBicubic;g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
        Color accent=Accent();Color bg1=prefs.Theme=="Classic"?Color.FromArgb(36,32,36):Mix(Color.FromArgb(24,25,30),accent,.095),bg2=Mix(Color.FromArgb(22,23,25),accent,.035);
        Rectangle all=new Rectangle(0,0,logical.Width,logical.Height);
        using(var p=Rounded(all,8))using(var b=new LinearGradientBrush(all,bg1,bg2,24f)){g.FillPath(b,p);using(var pen=new Pen(Mix(bg1,accent,.18)))g.DrawPath(pen,p);}
        Color primary=Color.FromArgb(245,244,241),secondary=Color.FromArgb(198,199,203);
        double? elapsed=PositionNow();double ratio=duration.HasValue&&duration.Value>0&&elapsed.HasValue?Math.Max(0,Math.Min(1,elapsed.Value/duration.Value)):0;
        if(prefs.Mode=="Compact"){
            PaintArt(g,new Rectangle(8,7,58,58),accent);
            TextAt(g,title,titleFont,new Rectangle(75,8,208,19),primary);TextAt(g,artist,artistFont,new Rectangle(75,27,208,16),secondary);
            TextAt(g,Clock(elapsed),timeFont,new Rectangle(75,45,34,21),secondary);TextAt(g,Clock(duration),timeFont,new Rectangle(255,45,30,21),secondary,StringAlignment.Far);
            PaintWave(g,new Rectangle(111,45,142,22),ratio,accent);if(hover&&!prefs.ClickThrough)DrawControls(g,accent,true);
        }else if(prefs.Mode=="Minimal"){
            TextAt(g,title,titleFont,new Rectangle(10,2,hover?169:199,18),primary);
            TextAt(g,artist,artistFont,new Rectangle(10,20,hover?169:199,15),secondary);
            if(hover&&!prefs.ClickThrough)DrawControls(g,accent,true);else TextAt(g,Clock(elapsed),timeFont,new Rectangle(216,5,45,29),secondary,StringAlignment.Far);
        }else{
            PaintArt(g,new Rectangle(8,8,60,60),accent);
            TextAt(g,title,titleFont,new Rectangle(77,8,264,18),primary);TextAt(g,artist,artistFont,new Rectangle(77,27,264,15),secondary);
            TextAt(g,Clock(elapsed),timeFont,new Rectangle(77,45,32,21),secondary);
            PaintWave(g,new Rectangle(111,45,103,21),ratio,accent);
            TextAt(g,Clock(duration),timeFont,new Rectangle(216,45,32,21),secondary,StringAlignment.Far);DrawControls(g,accent,true);
            using(var pen=new Pen(Mix(bg1,accent,.16)))g.DrawLine(pen,9,77,341,77);
            string line=prefs.ShowLyrics?LyricNow():"";
            if(prefs.ShowLyrics){bool missing=String.IsNullOrWhiteSpace(line);if(missing)line="Waiting for BitChord lyrics";
                if(missing)TextAt(g,line,artistFont,new Rectangle(12,81,326,52),secondary,StringAlignment.Center);
                else LyricAt(g,line,new RectangleF(12,81,326,52),primary);
            }else TextAt(g,Clock(elapsed)+"  /  "+Clock(duration),artistFont,new Rectangle(12,81,326,52),secondary,StringAlignment.Center);
        }
        using(var b=new SolidBrush(Mix(bg2,accent,.17)))g.FillRectangle(b,0,logical.Height-3,logical.Width,3);
        using(var b=new SolidBrush(accent))g.FillRectangle(b,0,logical.Height-3,(float)(logical.Width*ratio),3);
        g.Restore(saved);
    }
    protected override void OnPaint(PaintEventArgs e){base.OnPaint(e);PaintCard(e.Graphics);}
    Point LogicalPoint(Point p){return new Point((int)(p.X/EffectiveScale),(int)(p.Y/EffectiveScale));}
    protected override void OnMouseDown(MouseEventArgs e){
        base.OnMouseDown(e);if(e.Button!=MouseButtons.Left||prefs.ClickThrough)return;Point p=LogicalPoint(e.Location);
        if(hover||prefs.Mode=="Expanded"){
            if(prevBox.Contains(p)){SendCommand("previoustrack");return;}if(playBox.Contains(p)){SendCommand(playing?"pause":"play");return;}if(nextBox.Contains(p)){SendCommand("nexttrack");return;}
        }
        if(seekBox.Contains(p)&&duration.HasValue&&duration.Value>0){if(wire!=null)wire.Send(new{kind="command",action="seekto",seekTime=Math.Max(0,Math.Min(duration.Value,duration.Value*p.X/logical.Width))});return;}
        dragging=true;dragAnchor=Cursor.Position;windowAnchor=Location;Capture=true;
    }
    protected override void OnMouseMove(MouseEventArgs e){base.OnMouseMove(e);if(dragging){Point c=Cursor.Position;Location=new Point(windowAnchor.X+c.X-dragAnchor.X,windowAnchor.Y+c.Y-dragAnchor.Y);}}
    protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);if(dragging){dragging=false;Capture=false;ClampPosition();Save();}}
    void SendCommand(string action){if(wire!=null)wire.Send(new{kind="command",action=action});}
}



