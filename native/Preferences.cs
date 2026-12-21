using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;

internal sealed class Preferences {
    public string Mode { get; set; }
    public string Theme { get; set; }
    public double Scale { get; set; }
    public double Opacity { get; set; }
    public bool HidePaused {get;set;}
    public bool ClickThrough {get;set;}
    public bool LiveSpectrum {get;set;}
    public bool ShowLyrics {get;set;}
    public bool HasPosition {get;set;}
    public int X {get;set;}
    public int Y {get;set;}
    public Preferences(){Mode="Compact";Theme="Album";Scale=1;Opacity=1;LiveSpectrum=true;ShowLyrics=true;}
    static string PathName {get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"BitChordLocalOverlay","settings.json");}}
    public static Preferences Load(){return LoadFrom(PathName);}
    internal static Preferences LoadFrom(string path){
        try{var p=new JavaScriptSerializer().Deserialize<Preferences>(File.ReadAllText(path));if(p!=null){p.Validate();return p;}}catch{}
        return new Preferences();
    }
    public void Validate(){
        if(Mode!="Minimal"&&Mode!="Expanded")Mode="Compact";
        if(Theme!="Classic"&&Theme!="Midnight"&&Theme!="Amber"&&Theme!="Ice")Theme="Album";
        if(Double.IsNaN(Scale)||Double.IsInfinity(Scale)||Scale<0.7||Scale>1.8)Scale=1;
        if(Double.IsNaN(Opacity)||Double.IsInfinity(Opacity)||Opacity<0.45||Opacity>1)Opacity=1;
    }
    public void Save(){SaveTo(PathName);}
    internal void SaveTo(string path){try{Validate();Directory.CreateDirectory(Path.GetDirectoryName(path));File.WriteAllText(path,new JavaScriptSerializer().Serialize(this));}catch{}}
}

// Timed lyric lines are received from BitChord and held only in RAM.
internal sealed class AppLyricLine {public double time {get;set;} public double? end {get;set;} public string text {get;set;}}
internal sealed class AppLyricsTimeline {
    private readonly List<AppLyricLine> lines=new List<AppLyricLine>();
    public int Count{get{return lines.Count;}}
    public AppLyricsTimeline(AppLyricLine[] source){
        if(source==null)return;int budget=0;
        foreach(AppLyricLine line in source){
            if(line==null||Double.IsNaN(line.time)||Double.IsInfinity(line.time)||line.time<0||line.time>9999999)continue;
            string text=(line.text??"").Trim();if(text.Length>400)text=text.Substring(0,400);budget+=text.Length;if(budget>60000||lines.Count>=500)break;
            double? end=line.end;if(end.HasValue&&(Double.IsNaN(end.Value)||Double.IsInfinity(end.Value)||end.Value<line.time||end.Value>9999999))end=null;
            lines.Add(new AppLyricLine{time=line.time,end=end,text=text});
        }
        lines.Sort(delegate(AppLyricLine a,AppLyricLine b){return a.time.CompareTo(b.time);});
    }
    public string At(double seconds){
        int low=0,high=lines.Count-1,result=-1;
        while(low<=high){int mid=(low+high)/2;if(lines[mid].time<=seconds){result=mid;low=mid+1;}else high=mid-1;}
        if(result<0)return "♪";
        AppLyricLine line=lines[result];return (line.end.HasValue&&seconds>=line.end.Value)||String.IsNullOrEmpty(line.text)?"♪":line.text;
    }
}

