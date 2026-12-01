using Microsoft.Toolkit.Uwp.Notifications;
using System.Reflection;
using System.Text.Json;
class Checks{
 static void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);}
 static T Field<T>(Client c,string name)=>(T)typeof(Client).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(c)!;
 [STAThread] static void Main(string[] args){
    ApplicationConfiguration.Initialize();
    string root=args[0],home=Path.Combine(root,"home"),folder=Path.Combine(root,"exchange");
    Directory.CreateDirectory(folder);
    if(args.Length==2 && args[1]=="--notification"){
        var testState=new State(1,[new("2026-01-01T00:00","00:00","23:59",60,true)],[]);
        File.WriteAllText(Path.Combine(folder,"state.json"),JsonSerializer.Serialize(testState));
        using var testClient=new Client(new Store(home,folder),promptTitle:"Disposable notification check");
        using var verify=new System.Windows.Forms.Timer{Interval=500};
        verify.Tick+=(s,e)=>{
            var files=Directory.GetFiles(home,"answer-*.json");
            if(files.Length==0)return;
            var a=JsonSerializer.Deserialize<Answer>(File.ReadAllText(files.Single()))!;
            var testCard=Field<DesktopCard>(testClient,"card");
            Check(!string.IsNullOrWhiteSpace(a.activity)&&a.flag=="As intended","Windows shell delivered typed text and clicked intention");
            Check(testCard.Controls["headline"]!.Text.StartsWith("Saved at")&&!Field<Form>(testClient,"form").Visible,"desktop receipt visible and form closed");
            Check(File.ReadAllBytes(files[0]).SequenceEqual(File.ReadAllBytes(Path.Combine(folder,Path.GetFileName(files[0])))),"one exported answer matches local file");
            verify.Stop();testClient.ExitThread();
        };
        verify.Start();Application.Run(testClient);return;
    }
    var day=new DateTime(2026,11,27);
    Rule rule=new("2026-11-26T00:00","09:00","21:00",60,true);
    State state=new(1,[rule],[]);
    void Publish(State s)=>File.WriteAllText(Path.Combine(folder,"state.json"),JsonSerializer.Serialize(s));
    Publish(state);
    var db=new Store(home,folder);db.Refresh();
    Check(db.At(day.AddHours(8)).Next=="2026-11-27T09:00","next morning slot");
    Check(db.At(day.AddHours(21.99)).Slot=="2026-11-27T21:00"&&db.At(day.AddHours(22)).Slot==null,"last inclusive slot and expiry");
    var change=rule with{since="2026-11-27T09:20",start="09:30",minutes=30};
    Publish(state with{schedule=[rule,change]});db.Refresh();
    Check(db.At(day.AddMinutes(569)).Slot=="2026-11-27T09:00"&&db.At(day.AddMinutes(570)).Slot=="2026-11-27T09:30","history boundary");
    Check(db.At(day.AddMinutes(560)).End==day.AddMinutes(570),"countdown ends at earlier next slot");
    Directory.Move(folder,folder+"-offline");
    var fixedTime=day.AddMinutes(580);string slot=db.At(fixedTime).Slot!;
    try{db.Save("2026-11-27T09:00","old","Unsure","",()=>fixedTime);throw new Exception("accepted old draft");}catch(InvalidOperationException){}
    db.Save(slot,"Reading","As intended","test",()=>fixedTime);
    db=new Store(home,folder);db.Refresh();Check(db.Done(slot)&&!db.Ready.Contains(slot),"offline restart and expired draft");
    Check(db.DeliveryCounts=="0 synced   ·   1 offline   ·   0 awaiting sync","offline counter survives restart");
    Directory.Move(folder+"-offline",folder);db.Refresh();Check(db.Ready.Contains(slot),"delayed export");
    Check(db.DeliveryCounts=="0 synced   ·   0 offline   ·   1 awaiting sync","export awaits peer confirmation");
    db.ConfirmDelivery(db.Exported.ToArray());
    db=new Store(home,folder);db.Refresh();
    Check(db.DeliveryCounts=="1 synced   ·   0 offline   ·   0 awaiting sync","confirmed delivery survives restart");
    File.Copy(Directory.GetFiles(folder,"answer-*.json").Single(),Path.Combine(root,"import-answer.json"));
    var remote=new Answer("2026-11-27T10:00","Walk","Unsure","","2026-11-27T10:02");
    string remoteFile=Path.Combine(folder,"answer-"+Guid.NewGuid()+".json");
    File.WriteAllText(remoteFile,"{");db.Refresh();Check(!db.Done(remote.slot),"partial delivery ignored");
    File.WriteAllText(remoteFile,JsonSerializer.Serialize(remote));db.Refresh();db.Refresh();Check(db.Done(remote.slot),"remote completion and repeat delivery");
    File.WriteAllText(Path.Combine(folder,"state.json"),"{");db.Refresh();Check(db.At(fixedTime).Slot==slot,"partial state retains cache");
    var localName=Path.GetFileName(Directory.GetFiles(home,"answer-*.json").Single());
    var remoteName=Path.GetFileName(remoteFile);
    Publish(state with{completed=[slot,remote.slot], imported=[localName[7..^5],remoteName[7..^5]]});
    File.Delete(Path.Combine(folder,localName));
    db=new Store(home,folder);db.Refresh();
    Check(File.Exists(Path.Combine(folder,"cleanup-ready-windows.txt")),"announces cleanup support");
    Check(!File.Exists(Path.Combine(home,localName))&&!File.Exists(Path.Combine(folder,localName)),"acknowledged local answer retired before re-export");
    Check(!File.Exists(Path.Combine(home,"received",remoteName)),"acknowledged remote archive retired");
    db=new Store(home,folder);db.Refresh();
    Check(db.Journaled(slot)&&db.DeliveryCounts.StartsWith("1 journaled")&&!db.AwaitingPeer.Any(),"journal status survives restart");
    var now=Store.Now();Check(Math.Abs((now-DateTime.UtcNow).TotalMinutes-330)<0.1,"India timezone");
    Publish(new State(1,[new(Store.Stamp(now.AddDays(-1)),"00:00","23:59",5,true)],[]));
    var uiStore=new Store(Path.Combine(root,"ui"),folder);using var c=new Client(uiStore);c.Open();Application.DoEvents();
        var toast=ToastNotificationManagerCompat.History.GetHistory().Single(t=>t.Tag=="checkin-reply");
    string xml=toast.Content.GetXml();
    Check(xml.Contains("What were you doing?")&&!xml.Contains("Save check-in")&&Store.Flags.All(f=>xml.Contains(f.Replace("'","&apos;"))||xml.Contains(f)),"Windows received actionable toast with activity and intentions");
    var card=Field<DesktopCard>(c,"card");Console.WriteLine($"shell {DesktopCard.ShellView()} parent {DesktopCard.GetParent(card.Handle)}");Check(DesktopCard.GetParent(card.Handle)==DesktopCard.ShellView()&&DesktopCard.ShellView()!=IntPtr.Zero,"widget attached to Explorer desktop");
    Field<TextBox>(c,"activity").Text="UI sample";Field<ComboBox>(c,"flag").SelectedIndex=0;
    var button=Field<Button>(c,"save");button.PerformClick();button.PerformClick();Application.DoEvents();
    Check(Field<Label>(c,"title").Text.StartsWith("Saved")&&!Field<Panel>(c,"fields").Visible&&Directory.GetFiles(Path.Combine(root,"ui"),"answer-*.json").Length==1,"double Save yields one durable answer and immediate visible receipt");
    Field<Form>(c,"form").Hide();
    typeof(NotifyIcon).GetMethod("OnBalloonTipClicked",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(Field<NotifyIcon>(c,"tray"),null);
    Check(Field<Form>(c,"form").Visible && !Field<Panel>(c,"fields").Visible,"notification callback reopens current receipt");
        Publish(new State(1,[new(Store.Stamp(now.AddDays(-1)),"00:00","23:59",7,true)],[]));
    var isolated=Path.Combine(root,"reply-home");
    var replyFolder=Path.Combine(root,"reply-exchange");Directory.CreateDirectory(replyFolder);
    File.Copy(Path.Combine(folder,"state.json"),Path.Combine(replyFolder,"state.json"));
    var replyDb=new Store(isolated,replyFolder);
    using var replyClient=new Client(replyDb,false);
    var active=replyDb.At(Store.Now()).Slot!;
    replyClient.Reply(active,"Reading notes","Drifted");
    Check(replyDb.Local[active].activity=="Reading notes"&&replyDb.Local[active].flag=="Drifted"&&!Field<Form>(replyClient,"form").Visible,"notification reply saved and exported while form stays closed");
    var incoming=new Answer(active,"Watch test","Unsure","",Store.Stamp(Store.Now()));
    var newFile=Path.Combine(replyFolder,"answer-"+Guid.NewGuid()+".json");
    File.WriteAllText(newFile,JsonSerializer.Serialize(incoming));
    var deadline=DateTime.UtcNow.AddSeconds(5);
    while(!replyDb.Remote.ContainsKey(active)&&DateTime.UtcNow<deadline){
        Application.DoEvents();Thread.Sleep(20);
    }
    Check(replyDb.Remote.ContainsKey(active),"file watcher processes an incoming answer before fallback");
    replyClient.ExitThread();
    ToastNotificationManagerCompat.History.Clear();
    c.ExitThread();
 }
}










