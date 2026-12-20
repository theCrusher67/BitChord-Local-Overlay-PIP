using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Diagnostics;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using System.Drawing;

internal static class LocalHelper {
    static int Port;
    const string Origin="chrome-extension://hbclbdbgoeejmimfekjemilccheolgon";
    const string Endpoint="/bit-chord-overlay";
    static readonly string BaseDir=AppDomain.CurrentDomain.BaseDirectory;
    static string key;
    static TcpListener listener;
    static volatile bool stopping; static bool testMode;
    static readonly object gate=new object();
    static Session session;
    static JavaScriptSerializer Json(){return new JavaScriptSerializer { MaxJsonLength=1048576, RecursionLimit=16 };}
    static string Str(Dictionary<string,object> d,string k){object v;return d.TryGetValue(k,out v)?v as string:null;}
    static bool Flag(Dictionary<string,object> d,string k){object v;return d.TryGetValue(k,out v)&&v is bool&&(bool)v;}
    static double? Num(Dictionary<string,object> d,string k){
        object v;if(!d.TryGetValue(k,out v)||v==null||v is string||v is bool)return null;
        try{double n=Convert.ToDouble(v,System.Globalization.CultureInfo.InvariantCulture);return !Double.IsNaN(n)&&!Double.IsInfinity(n)&&n>=0&&n<=9999999?(double?)n:null;}catch{return null;}
    }
    static string Limit(string s,int n){return s==null?"":s.Length>n?s.Substring(0,n):s;}
    static List<object> CleanLyrics(Dictionary<string,object> d){
        object value;if(!d.TryGetValue("lyrics",out value)||value==null||value is string)return null;
        var source=value as System.Collections.IEnumerable;if(source==null)return null;
        var result=new List<object>();int budget=0;
        foreach(object entry in source){
            var line=entry as Dictionary<string,object>;if(line==null)continue;
            double? time=Num(line,"time"),end=Num(line,"end");if(!time.HasValue)continue;
            string text=Limit(Str(line,"text"),400);budget+=text.Length;if(budget>60000||result.Count>=500)break;
            result.Add(new{time=time.Value,end=end.HasValue&&end.Value>=time.Value?end:null,text=text});
        }
        return result.Count>0?result:null;
    }
    static void CloseCurrent(){Session s=session;session=null;if(s!=null)s.Close();}
    static string StatusPath {get{return Path.Combine(BaseDir,"helper-status.txt");}}
    static void Status(string message){try{File.WriteAllText(StatusPath,message+Environment.NewLine,Encoding.UTF8);}catch{}}
    static void ProbeStatus(string message){try{File.WriteAllText(Path.Combine(BaseDir,"probe-status.txt"),message+Environment.NewLine,Encoding.UTF8);}catch{}}
    static int ReadPort(){
        try{int p;if(Int32.TryParse(File.ReadAllText(Path.Combine(BaseDir,"port.txt")).Trim(),out p)&&p>=1024&&p<=65535)return p;}catch{}return 0;
    }
    static void SaveConnection(){
        string dir=Path.GetFullPath(Path.Combine(BaseDir,"..","extension"));Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir,"config.js"),"const KEY = '"+key+"';\r\nconst PORT = "+Port+";\r\n",Encoding.ASCII);
        File.WriteAllText(Path.Combine(BaseDir,"port.txt"),Port.ToString(),Encoding.ASCII);
    }
    static string MutexName(){
        using(var h=System.Security.Cryptography.SHA256.Create()){
            var hash=h.ComputeHash(Encoding.UTF8.GetBytes(key));return @"Local\BitChordLocalOverlay-"+BitConverter.ToString(hash).Replace("-","").Substring(0,24);
        }
    }
    static bool Probe(){
        Port=ReadPort();if(Port==0){ProbeStatus("The helper has not created its local port file yet.");return false;}
        try{
            using(var c=new TcpClient()){
                var result=c.BeginConnect(IPAddress.Loopback,Port,null,null);
                using(var wait=result.AsyncWaitHandle){if(!wait.WaitOne(1600))throw new IOException("TCP connection timed out.");c.EndConnect(result);}
                c.ReceiveTimeout=3000;c.SendTimeout=2000;
                using(var stream=c.GetStream()){
                    string body="{\"kind\":\"health\"}";
                    string request="POST "+Endpoint+" HTTP/1.1\r\nHost: 127.0.0.1:"+Port+"\r\nX-BitChord-Key: "+key+"\r\nContent-Type: application/json\r\nContent-Length: "+Encoding.UTF8.GetByteCount(body)+"\r\nConnection: close\r\n\r\n"+body;
                    byte[] bytes=Encoding.UTF8.GetBytes(request);stream.Write(bytes,0,bytes.Length);
                    string header=ReadHeader(stream);
                    string[] lines=header.Split(new[]{"\r\n"},StringSplitOptions.None);
                    if(!lines[0].StartsWith("HTTP/1.1 200 "))throw new IOException("Helper returned "+lines[0]+".");
                    int length=0;
                    foreach(var line in lines){if(line.StartsWith("Content-Length:",StringComparison.OrdinalIgnoreCase))Int32.TryParse(line.Substring(15).Trim(),out length);}
                    if(length<2||length>4096)throw new IOException("Unexpected probe response length.");
                    var response=Json().Deserialize<Dictionary<string,object>>(Encoding.UTF8.GetString(ReadExact(stream,length)));
                    if(Str(response,"kind")!="healthy")throw new IOException("Unexpected health response.");
                    ProbeStatus("Verified local helper at 127.0.0.1:"+Port+".");return true;
                }
            }
        }catch(Exception ex){ProbeStatus("Connection to 127.0.0.1:"+Port+" failed: "+ex.Message);return false;}
    }
    static bool TestSession(){
        testMode=true;
        const string id="11112222333344445555666677778888";
        try{
            var open=new Dictionary<string,object>{{"kind","open"},{"session",id}};
            if(!Json().Serialize(Handle(open)).Contains("\"ready\""))return false;
            var lyrics=new[]{new Dictionary<string,object>{{"time",40},{"end",45},{"text","Test line"}},new Dictionary<string,object>{{"time",46},{"end",50},{"text","Next test line"}}};
            var state=new Dictionary<string,object>{{"kind","state"},{"session",id},{"title","Night Drive"},{"artist","Sample Artist"},{"lyric","Test line"},{"lyrics",lyrics},{"elapsed",44},{"duration",127},{"rate",1},{"playing",true}};
            if(CleanLyrics(state)==null||CleanLyrics(state).Count!=2)return false;
            if(!Json().Serialize(Handle(state)).Contains("\"ok\""))return false;
            lock(gate){if(session==null||session.Ended)return false;session.Send(new{kind="togglevisibility"});session.Send(new{kind="reveal"});}
            var poll=new Dictionary<string,object>{{"kind","poll"},{"session",id}};
            if(!Json().Serialize(Handle(poll)).Contains("\"ok\""))return false;
            var close=new Dictionary<string,object>{{"kind","close"},{"session",id}};
            return Json().Serialize(Handle(close)).Contains("\"closed\"");
        }catch{return false;}finally{lock(gate)CloseCurrent();}
    }
    [STAThread] static void Main(string[] args){
        if(args.Length==1&&args[0]=="--selftest"){if(!TestSession())Environment.ExitCode=1;return;}
        try{key=File.ReadAllText(Path.Combine(BaseDir,"key.txt")).Trim();if(!Regex.IsMatch(key,"^[a-f0-9]{64}$"))throw new Exception("Invalid local key.");}
        catch(Exception e){Status("Local connection key unavailable: "+e.Message);if(args.Length==0)MessageBox.Show(e.Message,"BitChord helper");Environment.ExitCode=1;return;}
        if(args.Length==1&&args[0]=="--probe"){Environment.ExitCode=Probe()?0:1;return;}
        bool first;
        using(Mutex mutex=new Mutex(true,MutexName(),out first)){
            if(!first)return;
            Status("Starting BitChord local helper...");
            try{
                int saved=ReadPort();
                if(saved>0){
                    try{listener=new TcpListener(IPAddress.Loopback,saved);listener.ExclusiveAddressUse=true;listener.Start(16);}
                    catch(SocketException){if(listener!=null)listener.Stop();listener=null;}
                }
                if(listener==null){listener=new TcpListener(IPAddress.Loopback,0);listener.ExclusiveAddressUse=true;listener.Start(16);}
                Port=((IPEndPoint)listener.LocalEndpoint).Port;
                SaveConnection();
                Status("Listening on 127.0.0.1:"+Port+(saved>0&&saved!=Port?". Previous port was unavailable; reload the browser extension.":"."));
            }catch(Exception e){
                if(listener!=null)listener.Stop();Status("Unable to start the local helper: "+e.Message);
                if(args.Length==0)MessageBox.Show("Unable to start the BitChord local helper: "+e.Message,"BitChord helper");
                Environment.ExitCode=1;return;
            }
            var t=new Thread(Listen);t.IsBackground=true;t.Start();
            using(var cleanup=new System.Threading.Timer(delegate{lock(gate){if(session!=null&&(session.Ended||(DateTime.UtcNow-session.LastSeen).TotalMinutes>5))CloseCurrent();}},null,30000,30000)){
                Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
                bool test=args.Length==1&&args[0]=="--test";testMode=test;
                if(test)Application.Run(new ApplicationContext());
                else using(var tray=new NotifyIcon()){
                    var menu=new ContextMenuStrip();menu.Items.Add("BitChord helper is running").Enabled=false;
                    menu.Items.Add("Show mini player and restore mouse input",null,delegate{lock(gate){if(session!=null&&!session.Ended)session.Send(new{kind="reveal"});}});
                    menu.Items.Add("Toggle mini player visibility",null,delegate{lock(gate){if(session!=null&&!session.Ended)session.Send(new{kind="togglevisibility"});}});
                    menu.Items.Add("Close mini player",null,delegate{lock(gate)CloseCurrent();});
                    menu.Items.Add("Exit helper",null,delegate{Application.ExitThread();});
                    tray.Icon=SystemIcons.Application;tray.Text="BitChord helper (port "+Port+")";tray.ContextMenuStrip=menu;tray.Visible=true;
                    Application.Run(new ApplicationContext());tray.Visible=false;menu.Dispose();
                }
            }
            stopping=true;listener.Stop();lock(gate)CloseCurrent();
        }
    }
    static void Listen(){
        while(!stopping){try{TcpClient c=listener.AcceptTcpClient();ThreadPool.QueueUserWorkItem(delegate{Serve(c);});}catch(SocketException){if(stopping)return;}catch(ObjectDisposedException){return;}}
    }
    static string ReadHeader(Stream s){
        MemoryStream m=new MemoryStream();int x=0;
        while(m.Length<16384){int b=s.ReadByte();if(b<0)throw new IOException();m.WriteByte((byte)b);x=(x<<8)|b;if(x==0x0d0a0d0a)return Encoding.ASCII.GetString(m.ToArray());}throw new IOException("Header too large");
    }
    static byte[] ReadExact(Stream s,int n){byte[] b=new byte[n];int pos=0;while(pos<n){int r=s.Read(b,pos,n-pos);if(r<=0)throw new IOException();pos+=r;}return b;}
    static void Respond(Stream s,int status,object body,bool cors){
        byte[] b=body==null?new byte[0]:Encoding.UTF8.GetBytes(Json().Serialize(body));
        string reason=status==200?"OK":status==204?"No Content":status==403?"Forbidden":status==400?"Bad Request":"Error";
        string header="HTTP/1.1 "+status+" "+reason+"\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: "+b.Length+"\r\nConnection: close\r\nCache-Control: no-store\r\n";
        if(cors)header+="Access-Control-Allow-Origin: "+Origin+"\r\nAccess-Control-Allow-Methods: POST, OPTIONS\r\nAccess-Control-Allow-Headers: Content-Type, X-BitChord-Key\r\nAccess-Control-Allow-Private-Network: true\r\nVary: Origin\r\n";
        byte[] h=Encoding.ASCII.GetBytes(header+"\r\n");s.Write(h,0,h.Length);if(b.Length>0)s.Write(b,0,b.Length);
    }
    static void Serve(TcpClient client){
        using(client){try{
            client.ReceiveTimeout=4000;client.SendTimeout=4000;
            using(NetworkStream s=client.GetStream()){
                string[] lines=ReadHeader(s).Split(new[]{"\r\n"},StringSplitOptions.None);
                string[] req=lines[0].Split(' ');if(req.Length!=3||req[1]!=Endpoint){Respond(s,400,null,false);return;}
                var headers=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
                for(int i=1;i<lines.Length;i++){int at=lines[i].IndexOf(':');if(at>0){string name=lines[i].Substring(0,at).Trim();if(headers.ContainsKey(name)){Respond(s,400,null,false);return;}headers[name]=lines[i].Substring(at+1).Trim();}}
                string host,origin,token;headers.TryGetValue("Host",out host);headers.TryGetValue("Origin",out origin);headers.TryGetValue("X-BitChord-Key",out token);
                bool cors=origin==Origin;
                if(host!="127.0.0.1:"+Port||(origin!=null&&!cors)){Respond(s,403,null,false);return;}
                if(req[0]=="OPTIONS"&&cors){Respond(s,204,null,true);return;}
                if(req[0]!="POST"||token!=key){Respond(s,403,null,cors);return;}
                string len;int n;if(headers.ContainsKey("Transfer-Encoding")||!headers.TryGetValue("Content-Length",out len)||!Int32.TryParse(len,out n)||n<2||n>1048576){Respond(s,400,null,cors);return;}
                var data=Json().Deserialize<Dictionary<string,object>>(Encoding.UTF8.GetString(ReadExact(s,n)));
                Respond(s,200,Handle(data),cors);
            }
        }catch(Exception){}}
    }
    static object Handle(Dictionary<string,object> d){
        string kind=Str(d,"kind"),id=Str(d,"session");
        if(kind=="health")return new{kind="healthy"};
        if(id==null||!Regex.IsMatch(id,"^[a-f0-9]{32}$"))return new{kind="error",message="Invalid session."};
        lock(gate){
            if(kind=="open"){
                if(session!=null&&session.Id==id&&!session.Ended)return new{kind="ready"};
                CloseCurrent();
                try{session=new Session(id);if(!session.Ready.WaitOne(2500)||session.Ended){CloseCurrent();return new{kind="error",message="Player window did not start."};}return new{kind="ready"};}
                catch(Exception){CloseCurrent();return new{kind="error",message="Player executable could not be opened. Run Install Helper.cmd again."};}
            }
            if(session==null||session.Id!=id||session.Ended)return new{kind="closed"};
            session.LastSeen=DateTime.UtcNow;
            if(kind=="close"){CloseCurrent();return new{kind="closed"};}
            if(kind=="state")session.Send(new{kind="state",title=Limit(Str(d,"title"),300),artist=Limit(Str(d,"artist"),300),lyric=Limit(Str(d,"lyric"),400),lyrics=CleanLyrics(d),elapsed=Num(d,"elapsed"),duration=Num(d,"duration"),rate=Num(d,"rate"),playing=Flag(d,"playing"),clearArt=Flag(d,"clearArt")});
            else if(kind=="art"){string art=Str(d,"data");if(art!=null&&art.Length<=700000)session.Send(new{kind="art",data=art});}
            else if(kind!="poll")return new{kind="error",message="Unknown request."};
            var commands=new List<object>();Dictionary<string,object> command;while(commands.Count<32&&session.Commands.TryDequeue(out command))commands.Add(command);
            return new{kind="ok",commands=commands};
        }
    }
    sealed class Session{
        public readonly string Id;public DateTime LastSeen=DateTime.UtcNow;
        public volatile bool Ended;public readonly ManualResetEvent Ready=new ManualResetEvent(false);
        public readonly ConcurrentQueue<Dictionary<string,object>> Commands=new ConcurrentQueue<Dictionary<string,object>>();
        readonly Process proc;readonly object sendGate=new object();
        public Session(string id){
            Id=id;proc=new Process();proc.StartInfo=new ProcessStartInfo(Path.Combine(BaseDir,"BitChordOverlayHost.exe"),Origin+"/"+(testMode?" --test-session":"")){UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,CreateNoWindow=true,WorkingDirectory=BaseDir};
            if(!proc.Start())throw new Exception("Start failed");
            var t=new Thread(Read);t.IsBackground=true;t.Start();
        }
        void Read(){
            try{
                Stream s=proc.StandardOutput.BaseStream;
                while(true){int n=BitConverter.ToInt32(ReadExact(s,4),0);if(n<=0||n>1048576)break;
                    var d=Json().Deserialize<Dictionary<string,object>>(Encoding.UTF8.GetString(ReadExact(s,n)));
                    string k=Str(d,"kind");if(k=="ready")Ready.Set();else if(k=="closed")break;
                    else if(k=="command"&&Commands.Count<64){string a=Str(d,"action");if(a=="play"||a=="pause"||a=="nexttrack"||a=="previoustrack"||a=="seekto"||a=="lyricsmode")Commands.Enqueue(d);}
                }
            }catch{}finally{Ended=true;Ready.Set();}
        }
        public void Send(object value){
            lock(sendGate){if(Ended)return;try{byte[] b=Encoding.UTF8.GetBytes(Json().Serialize(value));var s=proc.StandardInput.BaseStream;byte[] n=BitConverter.GetBytes(b.Length);s.Write(n,0,4);s.Write(b,0,b.Length);s.Flush();}catch{Ended=true;}}
        }
        public void Close(){Send(new{kind="close"});try{proc.StandardInput.Close();}catch{}Ended=true;try{if(proc.WaitForExit(500))proc.Dispose();}catch{}}
    }
}




