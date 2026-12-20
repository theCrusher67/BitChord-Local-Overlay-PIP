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
    const int Port=46283;
    const string Origin="chrome-extension://hbclbdbgoeejmimfekjemilccheolgon";
    const string Endpoint="/bit-chord-overlay";
    static readonly string BaseDir=AppDomain.CurrentDomain.BaseDirectory;
    static string key;
    static TcpListener listener;
    static volatile bool stopping;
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
    static void CloseCurrent(){Session s=session;session=null;if(s!=null)s.Close();}
    [STAThread] static void Main(string[] args){
        try{key=File.ReadAllText(Path.Combine(BaseDir,"key.txt")).Trim();if(!Regex.IsMatch(key,"^[a-f0-9]{64}$"))throw new Exception("Invalid local key.");}
        catch(Exception e){if(args.Length==0)MessageBox.Show(e.Message,"BitChord helper");Environment.ExitCode=1;return;}
        if(args.Length==1&&args[0]=="--probe"){try{var r=(HttpWebRequest)WebRequest.Create("http://127.0.0.1:"+Port+Endpoint);r.Proxy=null;r.Method="POST";r.ContentType="application/json";r.Headers["X-BitChord-Key"]=key;r.Timeout=2500;byte[] b=Encoding.UTF8.GetBytes("{\"kind\":\"health\"}");r.ContentLength=b.Length;using(var s=r.GetRequestStream())s.Write(b,0,b.Length);using(var response=r.GetResponse())using(var rd=new StreamReader(response.GetResponseStream())){if(!rd.ReadToEnd().Contains("healthy"))Environment.ExitCode=1;}}catch{Environment.ExitCode=1;}return;}
        bool first;
        using(Mutex mutex=new Mutex(true,@"Local\BitChordLocalOverlayHelperV3",out first)){
            if(!first)return;
            try{listener=new TcpListener(IPAddress.Loopback,Port);listener.Start(16);}
            catch(Exception e){MessageBox.Show("Unable to start the BitChord local helper: "+e.Message,"BitChord helper");Environment.ExitCode=1;return;}
            var t=new Thread(Listen);t.IsBackground=true;t.Start();
            using(var cleanup=new System.Threading.Timer(delegate{lock(gate){if(session!=null&&(session.Ended||(DateTime.UtcNow-session.LastSeen).TotalMinutes>5))CloseCurrent();}},null,30000,30000)){
                Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
                bool test=args.Length==1&&args[0]=="--test";
                if(test)Application.Run(new ApplicationContext());
                else using(var tray=new NotifyIcon()){
                    var menu=new ContextMenuStrip();menu.Items.Add("BitChord helper is running").Enabled=false;
                    menu.Items.Add("Close mini player",null,delegate{lock(gate)CloseCurrent();});
                    menu.Items.Add("Exit helper",null,delegate{Application.ExitThread();});
                    tray.Icon=SystemIcons.Application;tray.Text="BitChord mini player helper";tray.ContextMenuStrip=menu;tray.Visible=true;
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
            if(kind=="state")session.Send(new{kind="state",title=Limit(Str(d,"title"),300),artist=Limit(Str(d,"artist"),300),elapsed=Num(d,"elapsed"),duration=Num(d,"duration"),playing=Flag(d,"playing"),clearArt=Flag(d,"clearArt")});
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
            Id=id;proc=new Process();proc.StartInfo=new ProcessStartInfo(Path.Combine(BaseDir,"BitChordOverlayHost.exe"),Origin+"/"){UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,CreateNoWindow=true,WorkingDirectory=BaseDir};
            if(!proc.Start())throw new Exception("Start failed");
            var t=new Thread(Read);t.IsBackground=true;t.Start();
        }
        void Read(){
            try{
                Stream s=proc.StandardOutput.BaseStream;
                while(true){int n=BitConverter.ToInt32(ReadExact(s,4),0);if(n<=0||n>1048576)break;
                    var d=Json().Deserialize<Dictionary<string,object>>(Encoding.UTF8.GetString(ReadExact(s,n)));
                    string k=Str(d,"kind");if(k=="ready")Ready.Set();else if(k=="closed")break;
                    else if(k=="command"&&Commands.Count<64){string a=Str(d,"action");if(a=="play"||a=="pause"||a=="nexttrack"||a=="previoustrack"||a=="seekto")Commands.Enqueue(d);}
                }
            }catch{}finally{Ended=true;Ready.Set();}
        }
        public void Send(object value){
            lock(sendGate){if(Ended)return;try{byte[] b=Encoding.UTF8.GetBytes(Json().Serialize(value));var s=proc.StandardInput.BaseStream;byte[] n=BitConverter.GetBytes(b.Length);s.Write(n,0,4);s.Write(b,0,b.Length);s.Flush();}catch{Ended=true;}}
        }
        public void Close(){Send(new{kind="close"});try{proc.StandardInput.Close();}catch{}Ended=true;try{if(proc.WaitForExit(500))proc.Dispose();}catch{}}
    }
}
