using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Management;
using System.Threading.Tasks;
using System.Windows.Threading;

public partial class Manager {
    // A window seen outside the manager must never enter the close list.
    sealed class DesktopWindow {
        public int Pid;
        public long Started;
        public string Command;
        public bool Same(DesktopWindow other){
            return other!=null&&Pid==other.Pid&&Started==other.Started;
        }
    }
    DesktopWindow observed;
    Account external;
    bool scanning,refreshPending,refreshingExternal;
    int launchGeneration;
    DateTime lastExternalRead;

    static DesktopWindow Inspect(int pid){
        try{
            using(var p=Process.GetProcessById(pid)){
                if(!String.Equals(p.ProcessName,"ChatGPT",StringComparison.OrdinalIgnoreCase)&&
                   !String.Equals(p.ProcessName,"Codex",StringComparison.OrdinalIgnoreCase))return null;
                if(p.MainModule.FileName.IndexOf(@"\WindowsApps\OpenAI.Codex_",StringComparison.OrdinalIgnoreCase)<0)return null;
                return new DesktopWindow{Pid=pid,Started=p.StartTime.ToUniversalTime().Ticks};
            }
        }catch(ArgumentException){}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
        return null;
    }
    static DesktopWindow DetectWindow(DesktopWindow previous,int testPid=0){
        // EnumWindows visits top-level windows in Z order, even while the manager has focus.
        DesktopWindow selected=null;
        EnumWindows((h,unused)=>{
            if(WindowScore(h,false,testPid!=0)==0)return true;
            uint pid;
            if(GetWindowThreadProcessId(h,out pid)==0)return true;
            if(testPid!=0){
                if(pid!=testPid)return true;
                selected=new DesktopWindow{Pid=testPid};return false;
            }
            var candidate=Inspect((int)pid);
            if(candidate==null)return true;
            if(selected==null||!IsIconic(h))selected=candidate;
            return IsIconic(h);
        },IntPtr.Zero);
        if(testPid!=0||selected==null)return selected;
        if(selected.Same(previous)&&!String.IsNullOrWhiteSpace(previous.Command))return previous;
        ReadWindowCommand(selected);
        if(selected.Same(previous)&&selected.Command==previous.Command)return previous;
        return selected;
    }
    static void ReadWindowCommand(DesktopWindow selected){
        try{
            using(var query=new ManagementObjectSearcher("SELECT CommandLine FROM Win32_Process WHERE ProcessId="+selected.Pid))
            {
                query.Options.Timeout=TimeSpan.FromSeconds(2);
                using(var result=query.Get()){
                    foreach(ManagementObject obj in result)selected.Command=obj["CommandLine"] as string;
                }
            }
        }catch(ManagementException){}catch(UnauthorizedAccessException){}catch(System.Runtime.InteropServices.COMException){}
    }
    Account ManagedWindow(DesktopWindow window){
        return accounts.FirstOrDefault(a=>a.Desktop&&MatchesProfile(window.Command,Profile(a)));
    }
    static bool SameLogin(Account a,Account b){
        return b!=null&&a.Id!=b.Id&&!String.IsNullOrWhiteSpace(a.Email)&&
            String.Equals(b.Email,a.Email,StringComparison.OrdinalIgnoreCase)&&b.DetectedPlan==a.DetectedPlan;
    }
    bool SharedLogin(Account a){
        return a!=external&&accounts.Any(x=>SameLogin(a,x));
    }
    Account ExternalMatch(){
        if(external==null||String.IsNullOrWhiteSpace(external.Email))return null;
        var matches=accounts.Where(a=>a.Desktop&&String.Equals(a.Email,external.Email,StringComparison.OrdinalIgnoreCase)
            &&(external.DetectedPlan==""||a.DetectedPlan==""||a.DetectedPlan==external.DetectedPlan)).ToArray();
        return matches.Length==1?matches[0]:null;
    }
    void SyncExternal(){
        if(external==null)return;
        var match=ExternalMatch();
        active=match==null?external.Id:match.Id;
        external.Name=match==null?"Codex":match.Name;
    }
    IEnumerable<Account> DisplayAccounts(){
        if(external!=null&&active==external.Id)yield return external;
        foreach(var a in accounts)yield return external!=null&&a.Id==active?external:a;
    }
    async void FocusExternal(){
        var window=observed;
        if(window!=null&&external!=null&&window.Same(Inspect(window.Pid))&&await Reveal(window.Pid,false))return;
        notice.Text=Lang.Get("Не удалось показать окно Codex");
        FollowWindow();
    }
    async void RefreshExternal(){
        if(external==null||refreshingExternal||launching||editing)return;
        var window=observed;
        var card=external;
        if(String.IsNullOrWhiteSpace(window.Command)||window.Command.IndexOf("--user-data-dir",StringComparison.OrdinalIgnoreCase)>=0){
            lastExternalRead=DateTime.UtcNow;
            card.Login="Нестандартный профиль · аккаунт не определён";
            Draw();return;
        }
        int generation=launchGeneration;
        refreshingExternal=true;
        lastExternalRead=DateTime.UtcNow;
        Result result=null;
        try{result=await Task.Run(()=>ReadLimits(null));}
        catch(Exception){ /* ApplyResult displays the connection error. */ }
        finally{refreshingExternal=false;}
        if(card!=external||!window.Same(Inspect(window.Pid)))return;
        if(!CanApply(generation,launchGeneration,launching,window,observed)){lastExternalRead=DateTime.MinValue;return;}
        card.Limits.Clear();card.Masked=card.DetectedPlan="";
        ApplyResult(card,result);
        if(result!=null&&result.account==null)card.Login="В стандартном профиле вход не найден";
        if(!editing)Draw();
        else lastExternalRead=DateTime.MinValue;
    }
    void SelectWindow(DesktopWindow window){
        CancelPending();observed=window;
        external=null;active="";
        if(tray!=null)tray.Text="GPT Manager";
        if(window==null)return;
        var managed=ManagedWindow(window);
        if(managed!=null){
            active=managed.Id;
            return;
        }
        external=new Account{Desktop=true,Name="Codex",Plan="Стандартный профиль",Login="Проверяем вход…"};
        active=external.Id;
        lastExternalRead=DateTime.MinValue;
    }
    async void FollowWindow(bool refresh=false){
        if(launching||editing)return;
        if(scanning){if(refresh)refreshPending=true;return;}
        scanning=true;
        int generation=launchGeneration;
        try{
            var previous=observed;
            var window=await Task.Run(()=>DetectWindow(previous));
            if(generation!=launchGeneration||launching||editing)return;
            if(window!=previous||(window!=null&&external==null&&!accounts.Any(a=>a.Id==active))){
                SelectWindow(window);
                Draw();
                refresh=true;
            }
            refresh|=refreshPending;
            refreshPending=false;
            if(refresh&&!accounts.Any(a=>a.Desktop))notice.Text=external!=null?Lang.Get("Codex открыт отдельно"):accounts.Count==0?Lang.Get("Добавьте аккаунт"):Lang.Get("Войдите в ChatGPT");
            if(external!=null&&(refresh||lastExternalRead==DateTime.MinValue))RefreshExternal();
        }catch(Exception){notice.Text=Lang.Get("Не удалось определить окно Codex");}
        finally{scanning=false;}
    }
    bool checkingHealth;
    static bool WindowResponds(DesktopWindow window){
        if(window==null||!window.Same(Inspect(window.Pid)))return true;
        var handles=ProfileWindows(window.Pid);
        return handles.All(h=>Responsive(h,window.Pid));
    }
    static bool UpdateHealth(Account a,bool responding){
        bool was=a.Unresponsive;
        a.MissedChecks=responding?0:Math.Min(2,a.MissedChecks+1);
        return was!=a.Unresponsive;
    }
    async void CheckHealth(){
        if(checkingHealth||editing||launching)return;
        checkingHealth=true;
        try{
            int generation=launchGeneration;
            var selected=observed;
            var targets=accounts.Where(a=>a.DesktopPid>0||a.MissedChecks>0)
                .ToDictionary(a=>a,a=>new DesktopWindow{Pid=a.DesktopPid,Started=a.ProcessTicks});
            var current=external??accounts.FirstOrDefault(a=>a.Id==active);
            if(current!=null&&selected!=null)targets[current]=selected;
            var reports=await Task.WhenAll(targets.Select(pair=>Task.Run(()=>new {
                Card=pair.Key,Responding=WindowResponds(pair.Value)
            })));
            if(generation!=launchGeneration||selected!=observed||editing||launching)return;
            bool changed=false;
            foreach(var report in reports){
                var a=report.Card;
                if(a!=external&&!accounts.Contains(a))continue;
                if(!UpdateHealth(a,report.Responding))continue;
                changed=true;
                var status=a.Unresponsive?Lang.Get("Окно не отвечает"):Lang.Get("Окно отвечает или закрыто");
                if(a!=external)Record(Lang.Get("Проверка окна"),a,status);
                if(a.Unresponsive&&tray!=null&&!System.IO.File.Exists(silentFile))
                    tray.ShowBalloonTip(4500,"GPT Manager",CardName(a)+" · "+status, System.Windows.Forms.ToolTipIcon.Warning);
            }
            if(changed)Draw();
        }catch(Exception){notice.Text=Lang.Get("Не удалось проверить отклик окна");}
        finally{checkingHealth=false;}
    }
    void StartMonitor(){
        var health=new DispatcherTimer{Interval=TimeSpan.FromSeconds(5)};
        health.Tick+=delegate{CheckHealth();};health.Start();
        var focus=new DispatcherTimer{Interval=TimeSpan.FromSeconds(2)};
        focus.Tick+=delegate{FollowWindow();};focus.Start();
        Activated+=delegate{FollowWindow((DateTime.UtcNow-lastExternalRead).TotalSeconds>5);};
        monitor.Interval=TimeSpan.FromSeconds(Interval);
        monitor.Tick+=delegate{Poll();};monitor.Start();
        Poll();
    }

    void TestSwitching(){
        var app=new Manager{strategy=Smart};
        var a=new Account{Name="A"};var b=new Account{Name="B"};var c=new Account{Name="C"};
        app.accounts=new List<Account>{a,b,c};app.active=a.Id;
        var fresh=new HashSet<string>{a.Id,b.Id,c.Id};
        foreach(var item in app.accounts){
            item.Limits.Add(new Quota{Automatic=true,Left=60,Reset=DateTime.Now.AddHours(3)});
            item.Limits.Add(new Quota{Automatic=true,Left=80,Reset=DateTime.Now.AddDays(4)});
        }
        a.Limits[0].Left=0;
        c.Limits[0].Left=99;c.Limits[1].Left=5;
        Check(app.Candidate(fresh)==b);
        c.Limits[1].Left=60;Check(app.Candidate(fresh)==c);
        b.Priority=5;
        Check(app.Candidate(fresh)==b&&app.Next()==b);
        b.EnterAt=61;Check(app.Candidate(fresh)==c);
        b.EnterAt=60;Check(app.Candidate(fresh)==b);
        a.LeaveAt=10;
        a.Limits[0].Left=11;Check(app.Candidate(fresh)==null);
        a.Limits[0].Left=-1;Check(app.Candidate(fresh)==null);
        a.Limits[0].Left=10;Check(app.Candidate(fresh)==b);
        app.strategy=0;c.Limits[1].Left=61;Check(app.Candidate(fresh)==c);c.Limits[1].Left=60;
        app.strategy=Smart;b.Priority=0;
        c.Limits[0].Left=80;b.Limits[0].Reset=DateTime.Now.AddMinutes(15);
        Check(app.Candidate(fresh)==b);
        b.SkipAuto=b.KeepOpen=true;Check(app.Candidate(fresh)==c&&app.Next()==b);
        Check(!UpdateHealth(c,false)&&app.Candidate(fresh)==null);
        Check(UpdateHealth(c,false)&&c.Unresponsive&&UpdateHealth(c,true)&&app.Candidate(fresh)==c);
        c.Limits[1].Reset=DateTime.Now.AddSeconds(-1);Check(app.Candidate(fresh)==null);
        Check(app.AllowCleanup(false)&&!app.AllowCleanup(true));
        app.Flip(app.closeAutoFile);Check(app.AllowCleanup(true));app.Flip(app.closeAutoFile);
        b.Priority=7;b.LeaveAt=15;
        app.Save();
        var saved=new Manager().accounts[1];Check(saved.KeepOpen&&saved.SkipAuto);
        Check(saved.Priority==7&&saved.LeaveAt==15&&saved.EnterAt==60);
    }
    void TestDetection(){
        var a=accounts[0];var b=accounts[1];
        a.DesktopPid=42;a.ProcessTicks=123;
        SelectWindow(new DesktopWindow{Pid=42,Started=123,Command="ChatGPT.exe --user-data-dir=\""+Profile(a)+"\\desktop\""});
        Check(active==a.Id&&external==null);
        SelectWindow(new DesktopWindow{Pid=42,Started=123,Command="ChatGPT.exe --user-data-dir=\""+Profile(b)+"\\desktop\""});
        Check(active==b.Id&&external==null);
        SelectWindow(new DesktopWindow{Pid=42,Started=123,Command="ChatGPT.exe"});
        Check(external!=null&&active!=a.Id);
        SelectWindow(new DesktopWindow{Pid=42,Started=456});
        Check(external!=null&&active==external.Id&&DisplayAccounts().Count()==3);
        var first=new Result{account=new Identity{type="chatgpt",email="alex@example.org",planType="plus"}};
        var second=new Result{account=new Identity{type="chatgpt",email="andy@example.org",planType="plus"}};
        ApplyResult(a,first);ApplyResult(b,second);ApplyResult(external,second);SyncExternal();
        Check(a.Masked==b.Masked&&active==b.Id&&DisplayAccounts().Count()==2&&b.DesktopPid==0);
        Draw();
        ApplyResult(external,first);SyncExternal();
        Check(active==a.Id&&a.ProcessTicks==123&&Candidate(new HashSet<string>{a.Id,b.Id})==null);
        ApplyResult(b,first);SyncExternal();Check(active==external.Id&&SharedLogin(b));
        b.DetectedPlan="Business";SyncExternal();Check(active==a.Id);
        ApplyResult(external,null);SyncExternal();Check(active==external.Id);
        Save();Check(!System.IO.File.ReadAllText(file).Contains("@example.org")&&new Manager().accounts.Count==2);
        SelectWindow(null);Check(active==""&&external==null);
        accounts.Clear();
        SelectWindow(new DesktopWindow{Pid=7,Started=100});
        Check(DisplayAccounts().Single()==external);
        Draw();
    }
}
