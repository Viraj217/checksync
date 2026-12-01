using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

record Rule(string since,string start,string end,int minutes,bool nudge);
record State(int version,Rule[] schedule,string[] completed,string[]? imported=null,string[]? cleanupClients=null);
record Answer(string slot,string activity,string flag,string note,string answered);
record Window(string? Slot,string? Next, DateTime? End);
class Store(string home,string folder)
{
    public static readonly string[] Flags=["As intended","Drifted","Unsure","Can't recall"];
    static readonly TimeZoneInfo Zone=TimeZoneInfo.FindSystemTimeZoneById("India Standard Time");
    public static DateTime Now()=>TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow,Zone);
    public static string Stamp(DateTime t)=>t.ToString("yyyy-MM-ddTHH:mm",CultureInfo.InvariantCulture);
    static DateTime Parse(string s)=>DateTime.ParseExact(s,"yyyy-MM-ddTHH:mm",CultureInfo.InvariantCulture);
    static TimeSpan Clock(string s)=>TimeSpan.ParseExact(s,@"hh\:mm",CultureInfo.InvariantCulture);
    public static Window Current(State? state,DateTime t)
    {
        DateTime? last=null,next=null; int minutes=0;
        if(state!=null) for(int i=0;i<state.schedule.Length;i++){
            var r=state.schedule[i]; var since=Parse(r.since);
            var until=i+1<state.schedule.Length?Parse(state.schedule[i+1].since):DateTime.MaxValue;
            var first=since.Date>t.Date?since.Date:t.Date.AddDays(-1);
            for(var day=first;day<=first.AddDays(2);day=day.AddDays(1))
                for(var s=day+Clock(r.start);s<=day+Clock(r.end);s=s.AddMinutes(r.minutes)){
                    if(s<since || s>=until) continue;
                    if(s<=t && (last==null||s>last)){last=s;minutes=r.minutes;}
                    if(s>t && (next==null||s<next))next=s;
                }
        }
        var end=last?.AddMinutes(minutes);
        if(next < end)end=next;
        return new(t<end?Stamp(last!.Value):null,next.HasValue?Stamp(next.Value):null,t<end?end:null);
    }
    public static void Atomic(string path,string raw,bool replace=false){
        var tmp=path+"."+Guid.NewGuid()+".tmp";
        try{
            using(var f=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                f.Write(System.Text.Encoding.UTF8.GetBytes(raw)); f.Flush(true);
            }
            File.Move(tmp,path,replace);
        }finally{File.Delete(tmp);}
    }
    State? state; string? cached;
    HashSet<string> importedFiles=[];
    public IEnumerable<string> AwaitingPeer=>Exported.Except(Confirmed).Except(importedFiles);
    public string Warning="";
    public readonly Dictionary<string,Answer> Local=new(), Remote=new();
    public readonly HashSet<string> Ready=new();
    readonly string cache=Path.Combine(home,"state.json");
    readonly HashSet<string> savedNames=[];
    readonly HashSet<string> readyFiles=[];
    public readonly HashSet<string> Exported=[];
    public readonly HashSet<string> Confirmed=[];
    bool statusLoaded;
    string StatusPath=>Path.Combine(home,"delivery.json");
    public string DeliveryCounts {
        get {
            int journaled=savedNames.Count(importedFiles.Contains);
            int synced=savedNames.Count(name=>Confirmed.Contains(name)&&!importedFiles.Contains(name));
            int waiting=savedNames.Count(name=>Exported.Contains(name)&&!Confirmed.Contains(name)&&!importedFiles.Contains(name));
            var counts=$"{synced} synced   ·   {savedNames.Count-journaled-synced-waiting} offline   ·   {waiting} awaiting sync";
            return journaled==0?counts:$"{journaled} journaled   ·   {counts}";
        }
    }
    void WriteDelivery()=>Atomic(StatusPath,JsonSerializer.Serialize(new[]{Exported.ToArray(),Confirmed.ToArray()}),true);
    public void ConfirmDelivery(IEnumerable<string> names){
        bool changed=false;
        foreach(var name in names)changed|=Confirmed.Add(name);
        if(changed)WriteDelivery();
    }
    public string ExchangeFolder=>folder;
    public string Marker=>Path.Combine(home,"last-notified");
    public Window At(DateTime t)=>Current(state,t);
    public bool Journaled(string slot)=>state?.completed.Contains(slot)==true;
    public bool Done(string s)=>Local.ContainsKey(s)||Remote.ContainsKey(s)||state?.completed.Contains(s)==true;
    public (string? Slot, Answer? Details) Latest(DateTime now){
        var cutoff=Stamp(now);
        var slot=Local.Keys.Concat(Remote.Keys).Concat(state?.completed ?? [])
            .Where(key=>string.CompareOrdinal(key,cutoff)<=0).Max(StringComparer.Ordinal);
        if(slot==null)return (null,null);
        return (slot,Local.GetValueOrDefault(slot)??Remote.GetValueOrDefault(slot));
    }
    void Load(string path,bool synced){
        var raw=File.ReadAllText(path); if(raw==cached)return;
        var v=JsonSerializer.Deserialize<State>(raw)!;
        if(v?.version!=1 || v.schedule is not {Length:>0} || v.completed==null)throw new InvalidDataException("Invalid state");
        string? prior=null;
        foreach(var r in v.schedule){
            Parse(r.since);
            if(string.CompareOrdinal(prior,r.since)>0||Clock(r.start)>Clock(r.end)||r.minutes is <5 or >720)throw new InvalidDataException("Invalid schedule");
            prior=r.since;
        }
        foreach(var s in v.completed)Parse(s);
        var imports=new HashSet<string>();
        foreach(var id in v.imported ?? []){
            if(!Guid.TryParseExact(id,"D",out var uuid)||uuid.ToString()!=id)
                throw new InvalidDataException("Invalid journal receipt");
            imports.Add($"answer-{id}.json");
        }
        if(synced)Atomic(cache,raw,true);
        importedFiles=imports;
        cached=raw;state=v;
    }
    static Answer Read(string path){
        var a=JsonSerializer.Deserialize<Answer>(File.ReadAllText(path))!;
        Parse(a.slot);Parse(a.answered);
        if(!Flags.Contains(a.flag)||string.IsNullOrWhiteSpace(a.activity)||a.note==null)throw new InvalidDataException();
        return a;
    }
    static IEnumerable<string> Files(string dir)=>Directory.EnumerateFiles(dir,"answer-*.json").Where(p=>{
        var n=Path.GetFileNameWithoutExtension(p);return Guid.TryParseExact(n.Substring(7),"D",out var id)&&n=="answer-"+id;
    });
    public void Refresh(){
        Directory.CreateDirectory(home);Warning="";
        if(!statusLoaded){
            if(File.Exists(StatusPath)){
                var sets=JsonSerializer.Deserialize<string[][]>(File.ReadAllText(StatusPath));
                if(sets is {Length:2}){Exported.UnionWith(sets[0]);Confirmed.UnionWith(sets[1]);}
            }
            savedNames.UnionWith(Exported);
            statusLoaded=true;
        }
        if(state==null && File.Exists(cache))try{Load(cache,false);}catch(Exception e){Warning=e.Message;}
        try{
            Load(Path.Combine(folder,"state.json"),true);
            if(state?.imported!=null && state.cleanupClients?.Contains("windows")!=true){
                var marker=Path.Combine(folder,"cleanup-ready-windows.txt");
                if(!File.Exists(marker))Atomic(marker,"1");
            }
        }catch{Warning="Waiting for valid sync state";}
        foreach(var p in Files(home)){
            var name=Path.GetFileName(p);
            var a=Read(p);
            savedNames.Add(name);
            if(importedFiles.Contains(name)){
                Exported.Add(name);
                WriteDelivery();
                File.Delete(p);
                if(Local.GetValueOrDefault(a.slot)==a)Local.Remove(a.slot);
                continue;
            }
            Local[a.slot]=a;
            if(readyFiles.Contains(name))continue;
            try{
                var target=Path.Combine(folder,Path.GetFileName(p));var raw=File.ReadAllText(p);
                if(!File.Exists(target))Atomic(target,raw);
                if(raw!=File.ReadAllText(target))throw new IOException("Conflicting sync file");
                if(Exported.Add(Path.GetFileName(p)))WriteDelivery();
                readyFiles.Add(name);
                Ready.Add(a.slot);
            }catch(Exception e){Warning="Export pending: "+e.Message;}
        }
        var archive=Path.Combine(home,"received");Directory.CreateDirectory(archive);
        foreach(var p in Files(archive)){
            if(importedFiles.Contains(Path.GetFileName(p))){File.Delete(p);continue;}
            var a=Read(p);Remote[a.slot]=a;
        }
        try{foreach(var p in Files(folder)){
            var dest=Path.Combine(archive,Path.GetFileName(p));
            if(importedFiles.Contains(Path.GetFileName(p))||File.Exists(dest)||File.Exists(Path.Combine(home,Path.GetFileName(p))))continue;
            try{var a=Read(p);Atomic(dest,JsonSerializer.Serialize(a));Remote[a.slot]=a;}catch{ /* Syncthing may still be replacing this file. */ }
        }}catch(IOException){}catch(UnauthorizedAccessException){}
    }
    public void Save(string slot,string activity,string flag,string note,Func<DateTime> clock){
        Refresh();var t=clock();
        if(At(t).Slot!=slot||Done(slot))throw new InvalidOperationException("This window has closed or was already answered.");
        if(flag=="Can't recall"&&string.IsNullOrWhiteSpace(activity))activity=flag;
        if(!Flags.Contains(flag)||string.IsNullOrWhiteSpace(activity))throw new InvalidOperationException("Enter an activity and select an intention.");
        var a=new Answer(slot,activity.Trim(),flag,note.Trim(),Stamp(t));
        var name="answer-"+Guid.NewGuid()+".json";
        Atomic(Path.Combine(home,name),JsonSerializer.Serialize(a));savedNames.Add(name);Local[slot]=a;
    }
}



