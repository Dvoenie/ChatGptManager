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
        public bool Matches(Account a){
            return a.Desktop&&a.DesktopPid==Pid&&a.ProcessTicks==Started;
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
        if(selected.Same(previous))return previous;
        try{
            using(var query=new ManagementObjectSearcher("SELECT CommandLine FROM Win32_Process WHERE ProcessId="+selected.Pid))
            using(var result=query.Get()){
                foreach(ManagementObject obj in result)selected.Command=obj["CommandLine"] as string;
            }
        }catch(ManagementException){}catch(UnauthorizedAccessException){}catch(System.Runtime.InteropServices.COMException){}
        return selected;
    }
    Account ManagedWindow(DesktopWindow window){
        return accounts.FirstOrDefault(window.Matches) ??
            accounts.FirstOrDefault(a=>a.Desktop&&MatchesProfile(window.Command,Profile(a)));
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
        notice.Text="Не удалось показать окно Codex";
        FollowWindow();
    }
    async void RefreshExternal(){
        if(external==null||refreshingExternal||launching||editing)return;
        var window=observed;
        var card=external;
        if(window.Command!=null&&window.Command.IndexOf("--user-data-dir",StringComparison.OrdinalIgnoreCase)>=0){
            lastExternalRead=DateTime.UtcNow;
            card.Login="Нестандартный профиль · аккаунт не определён";
            Draw();return;
        }
        refreshingExternal=true;
        lastExternalRead=DateTime.UtcNow;
        Result result=null;
        try{result=await Task.Run(()=>ReadLimits(null));}
        catch(Exception){ /* ApplyResult displays the connection error. */ }
        finally{refreshingExternal=false;}
        if(card!=external||!window.Same(Inspect(window.Pid)))return;
        if(launching){lastExternalRead=DateTime.MinValue;return;}
        card.Limits.Clear();card.Masked=card.DetectedPlan="";
        ApplyResult(card,result);
        if(result!=null&&result.account==null)card.Login="В стандартном профиле вход не найден";
        if(!editing)Draw();
        else lastExternalRead=DateTime.MinValue;
    }
    void SelectWindow(DesktopWindow window){
        observed=window;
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
            if(refresh&&!accounts.Any(a=>a.Desktop))notice.Text=external!=null?"Codex открыт отдельно":accounts.Count==0?"Добавьте аккаунт":"Войдите в ChatGPT";
            if(external!=null&&(refresh||lastExternalRead==DateTime.MinValue))RefreshExternal();
        }catch(Exception){notice.Text="Не удалось определить окно Codex";}
        finally{scanning=false;}
    }
    void StartMonitor(){
        var focus=new DispatcherTimer{Interval=TimeSpan.FromSeconds(2)};
        focus.Tick+=delegate{FollowWindow();};focus.Start();
        Activated+=delegate{FollowWindow((DateTime.UtcNow-lastExternalRead).TotalSeconds>5);};
        monitor.Interval=TimeSpan.FromSeconds(Interval);
        monitor.Tick+=delegate{Poll();};monitor.Start();
        Poll();
    }

    void TestDetection(){
        var a=accounts[0];var b=accounts[1];
        a.DesktopPid=42;a.ProcessTicks=123;
        SelectWindow(new DesktopWindow{Pid=42,Started=123});
        Check(active==a.Id&&external==null);
        SelectWindow(new DesktopWindow{Pid=43,Started=124,Command="ChatGPT.exe --user-data-dir=\""+Profile(b)+"\\desktop\""});
        Check(active==b.Id&&external==null);
        SelectWindow(new DesktopWindow{Pid=42,Started=456});
        Check(external!=null&&active==external.Id&&DisplayAccounts().Count()==3);
        var first=new Result{account=new Identity{type="chatgpt",email="alex@example.org",planType="plus"}};
        var second=new Result{account=new Identity{type="chatgpt",email="andy@example.org",planType="plus"}};
        ApplyResult(a,first);ApplyResult(b,second);ApplyResult(external,second);SyncExternal();
        Check(a.Masked==b.Masked&&active==b.Id&&DisplayAccounts().Count()==2&&b.DesktopPid==0);
        Draw();
        ApplyResult(external,first);SyncExternal();
        Check(active==a.Id&&a.ProcessTicks==123&&Candidate(new HashSet<string>{a.Id,b.Id})==null);
        ApplyResult(b,first);SyncExternal();Check(active==external.Id);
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
