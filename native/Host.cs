using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

internal sealed class MediaMessage {
    public string kind { get; set; } public string title { get; set; } public string artist { get; set; }
    public double? elapsed { get; set; } public double? duration { get; set; } public bool playing { get; set; }
    public string data { get; set; } public bool clearArt { get; set; }
}

internal static class Program {
    private const string AllowedOrigin = "chrome-extension://hbclbdbgoeejmimfekjemilccheolgon/";
    [STAThread] private static void Main(string[] args) {
        Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
        if (args.Length == 2 && args[0] == "--preview") {
            using (Overlay form = new Overlay(null)) using (Bitmap bmp = new Bitmap(292,76)) using (Graphics g=Graphics.FromImage(bmp)) {
                form.SetState(new MediaMessage { kind="state",title="All To Me",artist="GIVEON",elapsed=44,duration=127 });
                form.PaintCard(g); bmp.Save(args[1],System.Drawing.Imaging.ImageFormat.Png);
            }
            return;
        }
        if (args.Length == 1 && args[0] == "--selftest") {
            byte[] framed=Wire.Frame(new {kind="ready"});using(MemoryStream stream=new MemoryStream(framed)){
                MediaMessage msg=Wire.Read(stream);if(msg==null||msg.kind!="ready") Environment.ExitCode=1;
            }
            return;
        }
        if (args.Length == 0 || args[0].TrimEnd('/') != AllowedOrigin.TrimEnd('/')) return;
        using (Overlay form = new Overlay(new Wire(Console.OpenStandardInput(),Console.OpenStandardOutput()))) { Application.Run(form); }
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
    private readonly Wire wire;private string title="Waiting for music",artist="Start a track in BitChord";
    private double? elapsed,duration;private bool playing,hover,dragging;private Point dragAnchor,windowAnchor;
    private Bitmap artwork;private readonly System.Windows.Forms.Timer mouseTimer;
    private readonly Font titleFont=new Font("Segoe UI",9.1f,FontStyle.Bold), artistFont=new Font("Segoe UI",8.0f), timeFont=new Font("Segoe UI",7.3f), controlFont=new Font("Segoe UI Symbol",10.0f);
    private readonly Rectangle artBox=new Rectangle(8,7,58,58),prevBox=new Rectangle(164,45,24,22),playBox=new Rectangle(188,45,24,22),nextBox=new Rectangle(212,45,24,22);
    private readonly int[] ticks={6,11,8,14,18,9,16,12,20,9,14,17,8,13,18,10,16,6,14,19,9,12,7,13,16,8,12,7};
    public Overlay(Wire w){
        wire=w;FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;TopMost=true;DoubleBuffered=true;AutoScaleMode=AutoScaleMode.None;ClientSize=new Size(292,76);StartPosition=FormStartPosition.Manual;
        Rectangle a=Screen.PrimaryScreen.WorkingArea;Location=new Point(a.Left+14,a.Top+14);Text="BitChord frameless mini player";
        using(GraphicsPath p=Rounded(new Rectangle(0,0,292,76),8))Region=new Region(p);
        ContextMenuStrip menu=new ContextMenuStrip();menu.Items.Add("Reset to upper-left",null,delegate{Location=new Point(a.Left+14,a.Top+14);});menu.Items.Add("Close mini player",null,delegate{Close();});ContextMenuStrip=menu;
        mouseTimer=new System.Windows.Forms.Timer { Interval=150 };mouseTimer.Tick+=delegate{bool h=ClientRectangle.Contains(PointToClient(Cursor.Position));if(h!=hover){hover=h;Invalidate();}};
        Shown+=delegate{mouseTimer.Start();if(wire!=null){wire.Send(new {kind="ready"});Thread t=new Thread(ReadMessages);t.IsBackground=true;t.Start();}};
        FormClosed+=delegate{mouseTimer.Stop();if(wire!=null)wire.Send(new {kind="closed"});if(artwork!=null)artwork.Dispose();titleFont.Dispose();artistFont.Dispose();timeFont.Dispose();controlFont.Dispose();};
    }
    protected override bool ShowWithoutActivation {get{return true;}}
    protected override CreateParams CreateParams {get{CreateParams cp=base.CreateParams;cp.ExStyle|=0x80;return cp;}}
    public void SetState(MediaMessage s){
        title=String.IsNullOrEmpty(s.title)?"Waiting for music":s.title;artist=s.artist??"";elapsed=s.elapsed;duration=s.duration;playing=s.playing;
        if(s.clearArt&&artwork!=null){artwork.Dispose();artwork=null;}Invalidate();
    }
    private void ReadMessages(){
        try{while(true){MediaMessage s=wire.Read();if(s==null)break;if(s.kind=="state")BeginInvoke((Action)(()=>SetState(s)));else if(s.kind=="art"){
            try{byte[] bytes=Convert.FromBase64String(s.data??"");if(bytes.Length>512000)continue;Bitmap img;using(MemoryStream ms=new MemoryStream(bytes))using(Image source=Image.FromStream(ms,true,true)){if(source.Width>2048||source.Height>2048)continue;img=new Bitmap(source);}
                if(IsDisposed){img.Dispose();break;}BeginInvoke((Action)(()=>{if(artwork!=null)artwork.Dispose();artwork=img;Invalidate();}));
            }catch(Exception){}
        }else if(s.kind=="close")break;}}
        catch(Exception){}finally{try{if(!IsDisposed)BeginInvoke((Action)(()=>Close()));}catch(Exception){}}
    }
    private static GraphicsPath Rounded(RectangleF r,float radius){GraphicsPath p=new GraphicsPath();float n=radius*2;p.AddArc(r.Left,r.Top,n,n,180,90);p.AddArc(r.Right-n,r.Top,n,n,270,90);p.AddArc(r.Right-n,r.Bottom-n,n,n,0,90);p.AddArc(r.Left,r.Bottom-n,n,n,90,90);p.CloseFigure();return p;}
    private static string Clock(double? d){if(!d.HasValue||Double.IsNaN(d.Value)||Double.IsInfinity(d.Value)||d.Value<0)return "--:--";TimeSpan t=TimeSpan.FromSeconds(Math.Min(d.Value,999999));return t.TotalHours>=1?((int)t.TotalHours)+":"+t.Minutes.ToString("00")+":"+t.Seconds.ToString("00"):((int)t.TotalMinutes)+":"+t.Seconds.ToString("00");}
    private static void TextAt(Graphics g,string s,Font f,Rectangle r,Color c,TextFormatFlags more=0){TextRenderer.DrawText(g,s,f,r,c,TextFormatFlags.NoPadding|TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix|more);}
    internal void PaintCard(Graphics g){
        g.SmoothingMode=SmoothingMode.AntiAlias;g.InterpolationMode=InterpolationMode.HighQualityBicubic;
        Rectangle all=new Rectangle(0,0,292,76);
        using(GraphicsPath p=Rounded(all,8))using(LinearGradientBrush brush=new LinearGradientBrush(all,Color.FromArgb(36,32,36),Color.FromArgb(30,34,32),28f)){g.FillPath(brush,p);using(Pen border=new Pen(Color.FromArgb(78,70,70)))g.DrawPath(border,p);}
        using(GraphicsPath p=Rounded(artBox,5)){GraphicsState state=g.Save();g.SetClip(p);using(SolidBrush b=new SolidBrush(Color.FromArgb(52,49,57)))g.FillRectangle(b,artBox);
            if(artwork!=null){float scale=Math.Max((float)artBox.Width/artwork.Width,(float)artBox.Height/artwork.Height);float w=artwork.Width*scale,h=artwork.Height*scale;g.DrawImage(artwork,artBox.X+(artBox.Width-w)/2,artBox.Y+(artBox.Height-h)/2,w,h);}
            else{using(Font f=new Font("Segoe UI Symbol",23))TextAt(g,"♫",f,artBox,Color.FromArgb(156,147,148),TextFormatFlags.HorizontalCenter);}g.Restore(state);}
        TextAt(g,title,titleFont,new Rectangle(76,9,207,18),Color.FromArgb(248,245,241));TextAt(g,artist,artistFont,new Rectangle(76,28,207,15),Color.FromArgb(181,176,174));
        double ratio=duration.HasValue&&duration.Value>0&&elapsed.HasValue?Math.Max(0,Math.Min(1,elapsed.Value/duration.Value)):0;
        TextAt(g,Clock(elapsed),timeFont,new Rectangle(76,45,32,22),Color.FromArgb(222,215,208));TextAt(g,Clock(duration),timeFont,new Rectangle(258,45,26,22),Color.FromArgb(222,215,208),TextFormatFlags.Right);
        float origin=111,space=145f/ticks.Length;for(int i=0;i<ticks.Length;i++){
            RectangleF r=new RectangleF(origin+i*space,56-ticks[i]/2f,2.4f,ticks[i]);using(GraphicsPath p=Rounded(r,1.1f))using(SolidBrush b=new SolidBrush((i+0.5)/ticks.Length<=ratio?Color.FromArgb(233,173,120):Color.FromArgb(89,76,69)))g.FillPath(b,p);
        }
        using(SolidBrush b=new SolidBrush(Color.FromArgb(73,73,71)))g.FillRectangle(b,0,73,292,3);
        using(SolidBrush b=new SolidBrush(Color.FromArgb(138,201,180)))g.FillRectangle(b,0,73,(float)(292*ratio),3);
        if(hover){using(GraphicsPath p=Rounded(new Rectangle(161,45,78,22),4))using(SolidBrush b=new SolidBrush(Color.FromArgb(32,34,36)))g.FillPath(b,p);
            TextAt(g,"⏮",controlFont,prevBox,Color.White,TextFormatFlags.HorizontalCenter);TextAt(g,playing?"Ⅱ":"▶",controlFont,playBox,Color.White,TextFormatFlags.HorizontalCenter);TextAt(g,"⏭",controlFont,nextBox,Color.White,TextFormatFlags.HorizontalCenter);}
    }
    protected override void OnPaint(PaintEventArgs e){base.OnPaint(e);PaintCard(e.Graphics);}
    protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);if(e.Button!=MouseButtons.Left)return;
        if(hover&&prevBox.Contains(e.Location)){SendCommand("previoustrack");return;}if(hover&&playBox.Contains(e.Location)){SendCommand(playing?"pause":"play");return;}if(hover&&nextBox.Contains(e.Location)){SendCommand("nexttrack");return;}
        if(e.Y>=70&&duration.HasValue&&duration.Value>0){if(wire!=null)wire.Send(new{kind="command",action="seekto",seekTime=Math.Max(0,Math.Min(duration.Value,duration.Value*e.X/292.0))});return;}
        dragging=true;dragAnchor=Cursor.Position;windowAnchor=Location;Capture=true;
    }
    protected override void OnMouseMove(MouseEventArgs e){base.OnMouseMove(e);if(dragging){Point c=Cursor.Position;Location=new Point(windowAnchor.X+c.X-dragAnchor.X,windowAnchor.Y+c.Y-dragAnchor.Y);}}
    protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);dragging=false;Capture=false;}
    private void SendCommand(string action){if(wire!=null)wire.Send(new{kind="command",action=action});}
}
