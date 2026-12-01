using Microsoft.Toolkit.Uwp.Notifications;
using System.Runtime.InteropServices;

class DesktopCard:Form
{
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string cls,string? title);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h,int index);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h,int index,int value);
    [DllImport("user32.dll",SetLastError=true)] static extern IntPtr SetParent(IntPtr child,IntPtr parent);
    [DllImport("user32.dll")] internal static extern IntPtr GetParent(IntPtr h);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc callback,IntPtr p);
    delegate bool EnumProc(IntPtr h,IntPtr p);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h,IntPtr order,int x,int y,int w,int height,uint flags);
    internal static IntPtr ShellView(){
        IntPtr view=IntPtr.Zero;
        EnumWindows((h,p)=>{view=FindWindowEx(h,IntPtr.Zero,"SHELLDLL_DefView",null);return view==IntPtr.Zero;},IntPtr.Zero);
        return view;
    }
    protected override bool ShowWithoutActivation=>true;
    protected override CreateParams CreateParams {get{var p=base.CreateParams;p.ExStyle|=0x08000080;return p;}}
    static readonly Color Ink=Color.FromArgb(20,20,20), Paper=Color.FromArgb(246,245,241), Muted=Color.FromArgb(178,178,174);
    readonly Label headline=new(){Name="headline",UseMnemonic=false,AutoEllipsis=true,ForeColor=Paper,Font=new("Segoe UI Semibold",16)};
    readonly Label lastValue=new(), nextValue=new(), activityLine=new(), syncLine=new();
    readonly Panel mark=new();
    bool active;
    public DesktopCard(Action open){
        FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;Text="Check-In desktop";
        BackColor=Ink;AutoScaleMode=AutoScaleMode.None;Cursor=Cursors.Hand;
        float scale=DeviceDpi/96f;
        void Place(Control control,int x,int y,int width,int height){
            control.SetBounds((int)(x*scale),(int)(y*scale),(int)(width*scale),(int)(height*scale));
            Controls.Add(control);control.Click+=(s,e)=>open();
        }
        void Caption(string value,int x,int y){
            Place(new Label{Text=value,ForeColor=Muted,Font=new("Consolas",9)},x,y,value=="CHECK-IN"?94:60,21);
        }
        mark.Paint+=(s,e)=>{
            using var dot=new SolidBrush(active?Color.FromArgb(255,77,70):Muted);
            for(int row=0;row<3;row++)
                for(int col=0;col<3;col++)
                    e.Graphics.FillEllipse(dot,col*5*scale,row*5*scale,3*scale,3*scale);
        };
        Place(mark,18,16,16,16);Caption("CHECK-IN",41,15);
        Place(headline,16,37,323,40);
        Place(new Panel{BackColor=Color.FromArgb(66,66,64)},18,81,310,1);
        Caption("NEXT",18,96);Caption("LAST",18,121);
        foreach(var value in new[]{lastValue,nextValue,activityLine,syncLine}){
            value.ForeColor=Paper;value.Font=new("Segoe UI",10);value.AutoEllipsis=true;value.UseMnemonic=false;
        }
        Place(nextValue,85,91,244,26);Place(lastValue,85,116,244,26);
        activityLine.ForeColor=Muted;
        Place(activityLine,85,141,244,24);Place(syncLine,18,167,310,23);
        Click+=(s,e)=>open();
    }
    public void UpdateCard(string heading,string last,string next,string activity,string counts,bool writable){
        headline.Text=heading;lastValue.Text=last;nextValue.Text=next;activityLine.Text=activity;
        syncLine.Text=counts;
        if(active!=writable){active=writable;mark.Invalidate();}
        var shell=ShellView();if(shell==IntPtr.Zero){Hide();return;}
        int desiredHeight=194*DeviceDpi/96;
        if(GetParent(Handle)!=shell||!Visible||Height!=desiredHeight){
            Show();
            SetWindowLong(Handle,-16,(GetWindowLong(Handle,-16)&0x7fffffff)|0x40000000);
            SetParent(Handle,shell);
            var area=Screen.PrimaryScreen!.WorkingArea;var screen=SystemInformation.VirtualScreen;
            int width=346*DeviceDpi/96;
            SetWindowPos(Handle,IntPtr.Zero,area.Right-screen.Left-width-24,area.Top-screen.Top+24,width,desiredHeight,0x10);
        }
    }
}
class Client:ApplicationContext
{
    readonly Store db;
    readonly NotifyIcon tray=new(){Icon=SystemIcons.Application,Text="Check-In Sync"};
    readonly System.Windows.Forms.Timer timer=new();
    readonly System.Windows.Forms.Timer fallback=new(){Interval=60000};
    readonly System.Windows.Forms.Timer debounce=new(){Interval=200};
    FileSystemWatcher? watcher;
    DesktopCard? card;
    IntPtr desktop;
    readonly Form form=new(){Text="Check-In Sync",ClientSize=new(390,470),StartPosition=FormStartPosition.CenterScreen,Font=new("Segoe UI",10),FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false};
    readonly Label title=new(){AutoSize=false,Location=new(18,16),Size=new(354,64),Font=new("Segoe UI",13,FontStyle.Bold)};
    readonly Panel fields=new(){Location=new(18,80),Size=new(354,254)};
    readonly TextBox activity=new(),note=new();
    readonly ComboBox flag=new(){DropDownStyle=ComboBoxStyle.DropDownList};
    readonly Button save=new(){Text="Save",Size=new(100,35),Location=new(254,205),BackColor=Color.FromArgb(242,241,237),ForeColor=Color.Black,FlatStyle=FlatStyle.Flat};
    readonly Label overview=new(){Location=new(18,345),Size=new(354,120),AutoEllipsis=true};
    string? draft,notified; bool promptVisible; bool busy,quitting;
    readonly bool inlineReplies;
    readonly CancellationTokenSource shutdown=new();
    DateTime nextDeliveryCheck;
    bool checkingDelivery;
    readonly Icon appIcon=Icon.ExtractAssociatedIcon(Application.ExecutablePath)??SystemIcons.Application;
    readonly string promptTitle;
    public Client(Store store,bool inlineReplies=true,string promptTitle="Check-in"){
        this.promptTitle=promptTitle;
        form.Icon=appIcon;tray.Icon=appIcon;
        this.inlineReplies=inlineReplies;
        db=store;
        if(File.Exists(db.Marker))notified=File.ReadAllText(db.Marker);
        form.BackColor=Color.FromArgb(20,20,20);form.ForeColor=Color.WhiteSmoke;
        title.Font=new Font("Segoe UI Semibold",15);overview.ForeColor=Color.Silver;
        save.FlatAppearance.BorderSize=0;
        form.Controls.AddRange([title,fields,overview]);
        void Row(string label,Control input,int y){
            input.BackColor=Color.FromArgb(43,43,43);input.ForeColor=Color.WhiteSmoke;
            if(input is TextBox box)box.BorderStyle=BorderStyle.FixedSingle;
            fields.Controls.Add(new Label{Text=label,ForeColor=Color.Silver,AutoSize=true,Location=new(0,y)});
            input.SetBounds(0,y+22,354,28);fields.Controls.Add(input);
        }
        Row("Activity",activity,0);Row("Intention",flag,59);Row("Note (optional)",note,120);
        flag.Items.AddRange(Store.Flags);fields.Controls.Add(save);form.AcceptButton=save;
        save.Click+=(s,e)=>Submit();
        form.FormClosing+=(s,e)=>{if(!quitting){e.Cancel=true;form.Hide();}};
        var menu=new ContextMenuStrip();menu.Items.Add("Open check-in",null,(s,e)=>Open());menu.Items.Add("Quit",null,(s,e)=>ExitThread());
        tray.ContextMenuStrip=menu;tray.DoubleClick+=(s,e)=>Open();tray.BalloonTipClicked+=(s,e)=>Open();tray.Visible=true;
                if(inlineReplies){
            _=form.Handle;
            ToastNotificationManagerCompat.OnActivated+=OnToast;
        }
                _=form.Handle;
        timer.Tick+=(s,e)=>Render();
        fallback.Tick+=(s,e)=>{WatchFolder();Refresh();};
        debounce.Tick+=(s,e)=>{debounce.Stop();Refresh();};
        WatchFolder();Refresh();fallback.Start();
    }
    void WatchFolder(){
        if(watcher!=null && Directory.Exists(db.ExchangeFolder))return;
        watcher?.Dispose();watcher=null;
        try{
            watcher=new FileSystemWatcher(db.ExchangeFolder,"*.json"){SynchronizingObject=form};
            watcher.Changed+=QueueRefresh;watcher.Created+=QueueRefresh;
            watcher.Deleted+=QueueRefresh;watcher.Renamed+=QueueRefresh;
            watcher.Error+=(s,e)=>{watcher?.Dispose();watcher=null;debounce.Start();};
            watcher.EnableRaisingEvents=true;
        }catch(IOException){watcher?.Dispose();watcher=null;}
         catch(ArgumentException){watcher?.Dispose();watcher=null;}
         catch(UnauthorizedAccessException){watcher?.Dispose();watcher=null;}
    }
    void QueueRefresh(object sender,FileSystemEventArgs e){
        if(!quitting){debounce.Stop();debounce.Start();}
    }
    const string PromptTag="checkin-reply";
    ToastContentBuilder Prompt(string slot){
        var prompt=new ToastContentBuilder().AddArgument("slot",slot)
            .AddText(promptTitle+" · "+slot[11..]+" IST")
            .AddInputTextBox("activity","What were you doing?");
        foreach(var flag in Store.Flags)
            prompt.AddButton(new ToastButton().SetContent(flag).AddArgument("action","save")
                .AddArgument("flag",flag).SetBackgroundActivation());
        return prompt;
    }
    void OnToast(ToastNotificationActivatedEventArgsCompat activation){
        var args=ToastArguments.Parse(activation.Argument);
        if(!args.Contains("action")||args["action"]!="save"||!args.Contains("slot")){
            form.BeginInvoke(Open);return;
        }
        activation.UserInput.TryGetValue("activity",out var text);
        activation.UserInput.TryGetValue("flag",out var legacyFlag);
        var intention=args.Contains("flag")?args["flag"]:legacyFlag as string;
        form.BeginInvoke(()=>Reply(args["slot"],text as string??"",intention??""));
    }
    internal void Reply(string slot,string text,string intention){
        try{
            db.Save(slot,text,intention,"",Store.Now);
            Refresh();
        }catch(Exception e){
            Open();
            if(draft==slot&&!db.Done(slot)){activity.Text=text;flag.SelectedItem=intention;}
            MessageBox.Show(form,e.Message,"Check-in reply",MessageBoxButtons.OK,MessageBoxIcon.Information);
        }
    }
    public void Open(){Refresh();form.Show();form.Activate();}
    void Refresh(){
        if(busy)return;
        try{db.Refresh();Render();CheckDelivery();}catch(Exception e){title.Text="Check-In storage error\n"+e.Message;fields.Enabled=false;}
    }
    async void CheckDelivery(){
        if(checkingDelivery||DateTime.UtcNow<nextDeliveryCheck)return;
        var pending=db.AwaitingPeer.ToArray();
        if(pending.Length==0)return;
        checkingDelivery=true;nextDeliveryCheck=DateTime.UtcNow.AddSeconds(15);
        try{
            var confirmed=await Task.Run(()=>SyncStatus.Confirm(db.ExchangeFolder,pending,shutdown.Token));
            if(!quitting&&confirmed.Count>0){db.ConfirmDelivery(confirmed);Render();}
        }catch(Exception e) when(e is IOException or System.Net.Http.HttpRequestException or OperationCanceledException or System.Text.Json.JsonException or System.Xml.XmlException or UnauthorizedAccessException or InvalidOperationException or KeyNotFoundException or ArgumentException){
            // Keep unconfirmed answers queued while the local Syncthing API is unavailable.
        }finally{checkingDelivery=false;}
    }
    void Render(){
        var now=Store.Now();
        timer.Interval=60000-(now.Second*1000+now.Millisecond);
        timer.Stop();timer.Start();
        var w=db.At(now);var slot=w.Slot;
        bool writable=slot!=null&&!db.Done(slot);
        string text;
        if(writable)text=$"Check in now · {Math.Ceiling((w.End!.Value-now).TotalMinutes)} min left";
        else if(slot!=null && db.Local.TryGetValue(slot,out var a))
            text="Saved at "+a.answered[11..]+" IST\n"+a.activity+"  ·  "+a.flag+"\n"+(db.Ready.Contains(slot)?"Ready for Syncthing":"Saved on this device");
        else if(slot!=null && db.Journaled(slot))text="Recorded in journal · "+slot[11..]+" IST";
        else if(slot!=null)text="Completed on another device"+(db.Remote.TryGetValue(slot,out var remote)?"\n"+remote.activity+"  ·  "+remote.flag:"");
        else text=w.Next==null?"Waiting for a valid schedule":"Between check-ins";
        var shell=DesktopCard.ShellView();
        if(card==null||card.IsDisposed||shell!=desktop){
            card?.Dispose();card=new DesktopCard(Open);desktop=shell;
        }
                string When(string key){
            var t=DateTime.ParseExact(key,"yyyy-MM-ddTHH:mm",System.Globalization.CultureInfo.InvariantCulture);
            var day=t.Date==now.Date?"Today":t.Date==now.Date.AddDays(1)?"Tomorrow":t.Date==now.Date.AddDays(-1)?"Yesterday":t.ToString("dd MMM yyyy");
            return day+" "+t.ToString("HH:mm")+" IST";
        }
        var latest=db.Latest(now);
        var last=latest.Slot==null?"No completed check-in yet":When(latest.Slot);
        var detail=latest.Details is Answer answer?answer.activity.ReplaceLineEndings(" ")+" · "+answer.flag:"";
        var summary="Next: "+(w.Next==null?"Waiting for schedule":When(w.Next))+"\nLast: "+last;
        overview.Top=writable?345:165;
        form.ClientSize=new Size(form.ClientSize.Width,overview.Top+95);
        overview.Text=summary+(detail==""?"":"\n"+detail);
        var counts=db.DeliveryCounts;
        overview.Text+="\n"+counts;
        card.UpdateCard(text.Split('\n')[0],last,w.Next==null?"Waiting for schedule":When(w.Next),detail,counts,writable);
        title.Height=writable?64:140;title.Text=text+(db.Warning==""?"":"\n"+db.Warning);
        fields.Visible=writable;fields.Enabled=true;
        if(draft!=slot){activity.Clear();note.Clear();flag.SelectedIndex=-1;}
        draft=slot;
        var marker=inlineReplies?"actions:"+slot:slot;
        if(writable && notified!=marker){
            if(inlineReplies){
                Prompt(slot!).Show(toast=>toast.Tag=PromptTag);
                promptVisible=true;
            }
            else
            tray.ShowBalloonTip(8000,"Check-In Sync","Your "+slot![11..]+" IST check-in is open.",ToolTipIcon.Info);
            Store.Atomic(db.Marker,marker!,true);notified=marker;
        }else if(!writable && promptVisible){
            ToastNotificationManagerCompat.History.Remove(PromptTag);
            promptVisible=false;
        }
    }
    void Submit(){
        if(busy||draft==null)return;
        busy=true;fields.Enabled=false;title.Text="Saving…";form.Update();
        try{db.Save(draft,activity.Text,flag.Text,note.Text,Store.Now);Render();}
        catch(Exception e){title.Text=e.Message;MessageBox.Show(form,e.Message,"Check-in",MessageBoxButtons.OK,MessageBoxIcon.Information);}
        finally{busy=false;fields.Enabled=true;Refresh();}
    }
    protected override void ExitThreadCore(){quitting=true;shutdown.Cancel();if(inlineReplies)ToastNotificationManagerCompat.OnActivated-=OnToast;watcher?.Dispose();fallback.Dispose();debounce.Dispose();timer.Dispose();tray.Visible=false;tray.Dispose();card?.Dispose();form.Dispose();base.ExitThreadCore();}
}
class Program
{
    [STAThread] static void Main(string[] args){
        ApplicationConfiguration.Initialize();
        if(ToastNotificationManagerCompat.WasCurrentProcessToastActivated())args=[];
        string home=args.Length==2?args[1]:Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CheckSync");
        Directory.CreateDirectory(home);
        using var mutex=new Mutex(true,@"Local\CheckSync-"+Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(home).ToUpperInvariant()))),out bool first);
                using var openRequest=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\CheckSync.Open-"+Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(home).ToUpperInvariant()))));
        if(!first){openRequest.Set();return;}
        var settings=Path.Combine(home,"exchange.txt");
        if(args.Length>0)Store.Atomic(settings,Path.GetFullPath(args[0]),true);
        if(!File.Exists(settings)){
            using var pick=new FolderBrowserDialog{Description="Select the Check-In Sync exchange folder"};
            if(pick.ShowDialog()!=DialogResult.OK)return;
            Store.Atomic(settings,pick.SelectedPath);
        }
        using var client=new Client(new Store(home,File.ReadAllText(settings)),args.Length!=2);
        using var listener=new System.Windows.Forms.Timer{Interval=300};
        listener.Tick+=(s,e)=>{if(openRequest.WaitOne(0))client.Open();};
        listener.Start();
        Application.Run(client);
    }
}














