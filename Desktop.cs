using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Management;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

public partial class Manager {
    static readonly string local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    static string Profile(Account a){
        return Path.Combine(local,"GptManager","Desktop",Guid.ParseExact(a.Id,"N").ToString("N"));
    }
    static bool DesktopBinary(string exe){
        return exe.IndexOf(@"\WindowsApps\OpenAI.Codex_",StringComparison.OrdinalIgnoreCase)>=0&&
            (exe.EndsWith(@"\app\ChatGPT.exe",StringComparison.OrdinalIgnoreCase)||
             exe.EndsWith(@"\app\Codex.exe",StringComparison.OrdinalIgnoreCase));
    }
    static string DesktopExe(){
        var alias=Path.Combine(local,"Microsoft","WindowsApps","chatgpt-desktop.exe");
        // Prefer the actual app binary. The Windows alias can activate an existing default window.
        foreach(var name in new[]{"ChatGPT","Codex"})
        foreach(var p in Process.GetProcessesByName(name)){
            try{
                var exe=p.MainModule.FileName;
                if(DesktopBinary(exe))return exe;
            }catch(System.ComponentModel.Win32Exception){}catch(InvalidOperationException){}
            finally{p.Dispose();}
        }
        if(File.Exists(alias))return alias;
        throw new Exception(Lang.Get("Запустите ChatGPT для Windows с Codex или включите псевдоним chatgpt-desktop.exe в параметрах Windows."));
    }
    static ProcessStartInfo StartInfo(string exe,string dir,bool desktop,bool software=true){
        if(dir==null&&!desktop){
            return new ProcessStartInfo(exe,"app-server"){
                WorkingDirectory=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,
                RedirectStandardOutput=true,RedirectStandardError=true
            };
        }
        var home=Path.Combine(dir,"codex");
        var ui=Path.Combine(dir,"desktop");
        Directory.CreateDirectory(home);
        Directory.CreateDirectory(ui);
        var si=new ProcessStartInfo(exe,desktop?"--user-data-dir=\""+ui+"\"":"app-server"){
            WorkingDirectory=dir,UseShellExecute=false,CreateNoWindow=!desktop,
            RedirectStandardInput=!desktop,RedirectStandardOutput=!desktop,RedirectStandardError=!desktop
        };
        if(desktop&&software)si.Arguments+=" --disable-gpu";
        si.EnvironmentVariables.Remove("CODEX_CLI_PATH");
        si.EnvironmentVariables.Remove("ELECTRON_RUN_AS_NODE");
        si.EnvironmentVariables["CODEX_HOME"]=home;
        si.EnvironmentVariables["CODEX_ELECTRON_USER_DATA_PATH"]=ui;
        return si;
    }
    static int Instance(string dir){
        // A persisted PID can point to another card. Always resolve the actual profile argument.
        try{
            using(var query=new ManagementObjectSearcher("SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name='ChatGPT.exe' OR Name='Codex.exe'")){
                query.Options.Timeout=TimeSpan.FromSeconds(2);
                using(var result=query.Get()){
                    foreach(ManagementObject obj in result){
                        var cmd=obj["CommandLine"] as string;
                        if(!MatchesProfile(cmd,dir))continue;
                        int pid=Convert.ToInt32(obj["ProcessId"]);
                        if(FindWindowFor(pid,false)!=IntPtr.Zero&&Inspect(pid)!=null)return pid;
                    }
                }
                return 0;
            }
        }catch(ManagementException e){return e.ErrorCode==ManagementStatus.Timedout?-1:-2;}
        catch(UnauthorizedAccessException){return -2;}
        catch(System.Runtime.InteropServices.COMException){return -2;}
    }
    ProcessStartInfo ProjectStart(string exe,string dir,string link){
        var info=StartInfo(exe,dir,true,Software);
        if(link!=null)info.Arguments+=" \""+link+"\"";
        return info;
    }
    Process Launch(string dir){
        var exe=DesktopExe();
        try{return Process.Start(ProjectStart(exe,dir,null));}
        catch(System.ComponentModel.Win32Exception){
            var alias=Path.Combine(local,"Microsoft","WindowsApps","chatgpt-desktop.exe");
            if(String.Equals(exe,alias,StringComparison.OrdinalIgnoreCase)||!File.Exists(alias))throw;
            return Process.Start(ProjectStart(alias,dir,null));
        }
    }
    delegate bool Visitor(IntPtr h,IntPtr data);
    [DllImport("user32.dll")]static extern bool EnumWindows(Visitor visitor,IntPtr data);
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")]static extern IntPtr GetWindow(IntPtr h,uint command);
    [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr h,out Bounds rect);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetClassName(IntPtr h,StringBuilder name,int length);
    [DllImport("user32.dll")]static extern bool FlashWindow(IntPtr h,bool invert);
    [StructLayout(LayoutKind.Sequential)]struct Bounds { public int left,top,right,bottom; }

    static bool OwnedBy(IntPtr h,int pid){
        uint owner;
        return h!=IntPtr.Zero&&pid>0&&GetWindowThreadProcessId(h,out owner)!=0&&owner==pid;
    }
    static long WindowScore(IntPtr h,bool hidden,bool test){
        bool visible=IsWindowVisible(h);
        if((!visible&&!hidden)||GetWindow(h,4)!=IntPtr.Zero)return 0;
        var name=new StringBuilder(128);
        GetClassName(h,name,name.Capacity);
        if(test?!name.ToString().StartsWith("HwndWrapper["):name.ToString()!="Chrome_WidgetWin_1")return 0;
        Bounds rect;
        if(!GetWindowRect(h,out rect))return 0;
        long width=rect.right-rect.left,height=rect.bottom-rect.top;
        if(!IsIconic(h)&&(width<320||height<200))return 0;
        return (visible?1000000000L:0)+Math.Max(1L,width*height);
    }
    static IntPtr FindWindowFor(int pid,bool hidden,bool test=false){
        IntPtr best=IntPtr.Zero;
        long score=0;
        if(pid<=0)return best;
        EnumWindows((h,unused)=>{
            if(!OwnedBy(h,pid))return true;
            long rank=WindowScore(h,hidden,test);
            if(rank>score){best=h;score=rank;}
            return true;
        },IntPtr.Zero);
        return best;
    }
    static bool Focused(int pid){
        var h=GetForegroundWindow();
        return OwnedBy(h,pid)&&IsWindowVisible(h)&&!IsIconic(h);
    }
    static async Task<bool> Reveal(int pid,bool hidden,bool test=false){
        var h=FindWindowFor(pid,hidden,test);
        if(h==IntPtr.Zero)return false;
        if(IsIconic(h))ShowWindowAsync(h,9);
        else if(!IsWindowVisible(h))ShowWindowAsync(h,5);
        var origin=GetForegroundWindow();
        for(int i=0;i<4;i++){
            if(!OwnedBy(h,pid)||ChangedFocus(origin,pid))return false;
            if(IsWindowVisible(h)&&!IsIconic(h))SetForegroundWindow(h);
            await Task.Delay(90);
            if(Focused(pid)&&IsWindowVisible(h)&&!IsIconic(h))return true;
        }
        return false;
    }
    string keepFile=Path.Combine(root,"keep-windows");
    string gpuFile=Path.Combine(root,"hardware-rendering");
    string closeAutoFile=Path.Combine(root,"close-on-auto");
    bool ProtectAuto {get{return !File.Exists(closeAutoFile);}}
    bool CloseOthers {get{return !File.Exists(keepFile);}}
    bool Software {get{return !File.Exists(gpuFile);}}
    [DllImport("user32.dll",SetLastError=true)]
    static extern IntPtr SendMessageTimeout(IntPtr hwnd,uint msg,IntPtr wp,IntPtr lp,uint flags,uint timeout,out IntPtr result);
    [DllImport("user32.dll")]static extern bool PostMessage(IntPtr hwnd,uint msg,IntPtr wp,IntPtr lp);
    static bool Responsive(IntPtr h,int pid){
        IntPtr result;
        return OwnedBy(h,pid)&&SendMessageTimeout(h,0,IntPtr.Zero,IntPtr.Zero,0x22,700,out result)!=IntPtr.Zero;
    }
    static bool MatchesProfile(string command,string dir){
        if(String.IsNullOrWhiteSpace(command)||command.IndexOf("--type=",StringComparison.OrdinalIgnoreCase)>=0)return false;
        var flags=System.Text.RegularExpressions.RegexOptions.IgnoreCase|System.Text.RegularExpressions.RegexOptions.CultureInvariant;
        if(System.Text.RegularExpressions.Regex.Matches(command,@"(?:^|\s)""?--user-data-dir(?:=|\s)",flags).Count!=1)return false;
        string path=Path.Combine(dir,"desktop");
        return System.Text.RegularExpressions.Regex.IsMatch(command,
            @"(?:^|\s)""?--user-data-dir(?:=|\s+)""?"+System.Text.RegularExpressions.Regex.Escape(path)+@"\\?""?(?:\s|$)",flags);
    }
    static bool ConfirmProfile(int pid,long started,string dir){
        var window=Inspect(pid);
        if(window==null||window.Started!=started)return false;
        ReadWindowCommand(window);
        return MatchesProfile(window.Command,dir)&&window.Same(Inspect(pid))&&HasWindow(pid);
    }
    static bool Verified(Account a,int target){
        return a.DesktopPid>0&&target>0&&a.DesktopPid!=target&&a.ProcessTicks>0&&
            ConfirmProfile(a.DesktopPid,a.ProcessTicks,Profile(a));
    }
    static List<IntPtr> ProfileWindows(int pid){
        var handles=new List<IntPtr>();
        EnumWindows((h,unused)=>{
            if(OwnedBy(h,pid)&&GetWindow(h,4)==IntPtr.Zero&&IsWindowVisible(h)){
                var name=new StringBuilder(128);GetClassName(h,name,128);
                if(name.ToString()=="Chrome_WidgetWin_1")handles.Add(h);
            }
            return true;
        },IntPtr.Zero);
        return handles;
    }
    static bool CloseManaged(Account a,int target){
        try{
            int pid=a.DesktopPid;
            if(pid<=0||pid==target||ProfileWindows(pid).Count==0)return true;
            if(!Verified(a,target))return false;
            foreach(var h in ProfileWindows(pid)){
                if(a.KeepOpen||!Responsive(h,pid)||!Focused(target)||!OwnedBy(h,pid)||!PostMessage(h,0x10,IntPtr.Zero,IntPtr.Zero))return false;
            }
            for(int i=0;i<12&&ProfileWindows(pid).Count>0;i++)System.Threading.Thread.Sleep(125);
            return ProfileWindows(pid).Count==0;
        }catch(Exception){return false;}
    }
    bool AllowCleanup(bool automatic){
        return CloseOthers&&(!automatic||!ProtectAuto);
    }
    async Task<int> ClosePreviousWindows(Account current,int pid,bool automatic){
        if(!AllowCleanup(automatic)||!Focused(pid))return 0;
        var others=accounts.Where(x=>x!=current&&!x.KeepOpen&&!x.Unresponsive&&x.Desktop&&x.DesktopPid>0&&x.DesktopPid!=pid).ToArray();
        var result=await Task.WhenAll(others.Select(x=>Task.Run(()=>CloseManaged(x,pid))));
        return result.Count(x=>!x);
    }
    static string Mask(string email){
        if(String.IsNullOrEmpty(email))return "";
        int at=email.IndexOf('@');
        return at<1?"":email.Substring(0,1)+"***"+email.Substring(at);
    }
    bool launching,polling;
    TextBlock notice=T(Lang.Get("Лимиты Codex обновляются раз в минуту"),13,muted);
    async void Open(Account a,bool automatic=false,bool continueProject=false){
        if(editing)return;
        if(launching){notice.Text=Lang.Get("Дождитесь открытия окна ChatGPT");return;}
        if(!accounts.Contains(a))return;
        CancelPending();
        var origin=GetForegroundWindow();
        var timer=Stopwatch.StartNew();
        var failure=SwitchIssue.Start;
        bool repeat=failedProfile==a&&linkSent&&sentProject==SelectedProject;
        sentProject=null;linkSent=false;
        launching=true;launchGeneration++;
        failedProfile=null;notice.ToolTip=null;
        if(repeat||switchIssue!=SwitchIssue.None){switchIssue=SwitchIssue.None;Draw();}
        notice.Text=Lang.Get("Ищем окно ChatGPT…");
        try{
            var project=continueProject||a.Id!=active||external!=null?SelectedProject:null;
            bool missing=project!=null&&!Directory.Exists(project.Folder);
            string link=project==null||missing?null:ProjectLink(project);
            if(missing&&continueProject){failure=SwitchIssue.Folder;throw new IOException();}
            string dir=Profile(a);
            int pid=await LookupProfile(dir);
            if(pid<0){failure=pid==-1?SwitchIssue.Lookup:SwitchIssue.WrongProfile;throw new IOException();}
            if(ChangedFocus(origin,pid)){failure=SwitchIssue.Focus;throw new OperationCanceledException();}
            if(!accounts.Contains(a)||editing)return;
            bool existing=HasWindow(pid);
            if(!existing){
                notice.Text=Lang.Get("Открываем «")+CardName(a)+"»…";
                // A launcher can return a relay PID. Do not send project data until the target is verified.
                using(var launcher=Launch(dir)){
                    for(int i=0;i<24&&timer.ElapsedMilliseconds<12000;i++){
                        await Task.Delay(450);
                        pid=await LookupProfile(dir);
                        if(pid<0){failure=pid==-1?SwitchIssue.Lookup:SwitchIssue.WrongProfile;throw new IOException();}
                        if(HasWindow(pid))break;
                        if(ChangedFocus(origin,pid)&&i>=2){
                            failure=SwitchIssue.WrongProfile;throw new OperationCanceledException();
                        }
                    }
                }
            }
            failure=SwitchIssue.Missing;
            var handle=FindWindowFor(pid,false);
            if(handle==IntPtr.Zero)throw new IOException();
            failure=SwitchIssue.WrongProfile;
            var bound=Inspect(pid);
            if(bound==null||!await Task.Run(()=>ConfirmProfile(pid,bound.Started,dir)))throw new IOException();
            if(ChangedFocus(origin,pid)){failure=SwitchIssue.Focus;throw new OperationCanceledException();}
            failure=SwitchIssue.Focus;
            if(!await Reveal(pid,false)){
                if(OwnedBy(handle,pid))FlashWindow(handle,true);
                else failure=SwitchIssue.Missing;
                throw new OperationCanceledException();
            }
            notice.Text=Lang.Get("Ждём отклика ChatGPT…");
            failure=await WaitForReady(pid);
            if(failure!=SwitchIssue.None)throw new OperationCanceledException();
            if(existing&&repeat){linkSent=true;sentProject=project;}
            if(link!=null&&(!existing||!repeat)){
                failure=SwitchIssue.Project;
                // Never fall back to the Windows alias when passing a project draft.
                using(var target=Process.GetProcessById(pid)){
                    var exe=target.MainModule.FileName;
                    if(!DesktopBinary(exe)||target.StartTime.ToUniversalTime().Ticks!=bound.Started||target.HasExited)
                        throw new IOException();
                    using(var relay=Process.Start(ProjectStart(exe,dir,link))){
                        await Task.Delay(350);
                        if(relay.HasExited&&relay.ExitCode!=0)throw new IOException();
                        linkSent=true;sentProject=project;
                    }
                }
                failure=await WaitForReady(pid);
                if(failure!=SwitchIssue.None)throw new OperationCanceledException();
            }
            if(!accounts.Contains(a))return;
            failure=SwitchIssue.WrongProfile;
            if(!await Task.Run(()=>ConfirmProfile(pid,bound.Started,dir)))throw new IOException();
            failure=SwitchIssue.Focus;
            if(!Focused(pid))throw new OperationCanceledException();
            foreach(var other in accounts.Where(x=>x!=a&&x.DesktopPid==pid)){
                other.DesktopPid=0;other.ProcessTicks=0;
            }
            a.DesktopPid=pid;a.ProcessTicks=bound.Started;
            external=null;
            observed=bound;
            a.MissedChecks=0;
            a.Desktop=true;active=a.Id;a.Opened=DateTime.Now;
            failure=SwitchIssue.Save;
            Save();Draw();
            int left=continueProject||missing||(project!=null&&MemoryEnabled(project))||SharedLogin(a)?0:await ClosePreviousWindows(a,pid,automatic);
            Record(automatic?Lang.Get("Автопереход"):Lang.Get("Открытие"),a,left==0?Lang.Get("Готово"):Lang.Get("Остались окна"));
            if(SharedLogin(a)){notice.Text=Lang.Get("Одинаковый вход в нескольких профилях");return;}
            if(left>0){notice.Text=Lang.Get("Профиль открыт. Не удалось закрыть других окон: ")+left;return;}
            if(missing){notice.Text=Lang.Get("Профиль открыт, папка недоступна. Другие окна сохранены.");return;}
            notice.Text=link==null?Lang.Get("Открыт профиль «")+CardName(a)+"»":Lang.Get("Проверьте папку в Codex · ")+(Private?Lang.Get("Проекты"):ProjectName(project));
        }catch(Exception){
            ShowFailure(a,failure,automatic,continueProject,timer.ElapsedMilliseconds);
            return;
        }finally{launching=false;}
        int completed=launchGeneration;
        await Task.Delay(10000);
        if(completed==launchGeneration&&!launching&&!automatic&&active==a.Id)Poll();
    }

    static string Cli(){
        var bin=Path.Combine(local,"OpenAI","Codex","bin");
        if(Directory.Exists(bin)){
            var exe=Directory.GetDirectories(bin).Select(d=>Path.Combine(d,"codex.exe"))
                .Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
            if(exe!=null)return exe;
        }
        throw new Exception(Lang.Get("Откройте Codex в приложении ChatGPT, чтобы установить компонент Codex."));
    }
    public class Rpc {
        public int? id;
        public Result result;
    }
    public class Identity {public string type,planType,email;}
    public class Result {public Snapshot rateLimits;public Identity account;}
    static string PlanName(string value){
        if(String.IsNullOrWhiteSpace(value)||value=="unknown")return "";
        return System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(value.Replace('_',' ').ToLowerInvariant());
    }
    static bool ApplyResult(Account a,Result result){
        a.Email="";
        if(result==null){a.Login="Ошибка связи";return false;}
        if(result.account==null||result.account.type!="chatgpt"){
            a.Login=result.account==null?"Нужен вход":"Другой тип входа";
            a.Masked="";a.DetectedPlan="";
            a.Limits.RemoveAll(q=>q.Automatic);
            return false;
        }
        a.Email=(result.account.email??"").Trim();
        a.Masked=Mask(a.Email);
        a.DetectedPlan=PlanName(result.account.planType);
        var limits=ParseSnapshot(result.rateLimits);
        a.Login=limits.Count==0?"Вход есть, лимиты недоступны":"Вход выполнен";
        if(limits.Count==0)return false;
        a.Limits.RemoveAll(q=>q.Automatic);a.Limits.AddRange(limits);
        return true;
    }
    public class Snapshot { public WindowLimit primary,secondary; }
    public class WindowLimit { public double? usedPercent; public long? resetsAt; public int? windowDurationMins; }
    static List<Quota> ParseSnapshot(Snapshot snapshot){
        var list=new List<Quota>();
        if(snapshot==null)return list;
        foreach(var w in new[]{snapshot.primary,snapshot.secondary}){
            if(w==null||!w.usedPercent.HasValue||!(w.usedPercent>=0&&w.usedPercent<=100))continue;
            int m=w.windowDurationMins??0;
            string duration=m<=0?(w==snapshot.primary?"основной":"дополнительный"):
                m==10080?"неделя":m%60==0?m/60+" ч":m+" мин";
            list.Add(new Quota{Automatic=true,Label="Codex · "+duration,
                Left=(int)Math.Ceiling(100-w.usedPercent.Value),Updated=DateTime.Now,
                Reset=w.resetsAt.HasValue?DateTimeOffset.FromUnixTimeSeconds(w.resetsAt.Value).LocalDateTime:default(DateTime)});
        }
        return list;
    }
    static async Task<Result> Reply(Process p,int id){
        var json=new JavaScriptSerializer();
        while(true){
            string line=await p.StandardOutput.ReadLineAsync().ConfigureAwait(false);
            if(line==null)throw new IOException();
            var msg=json.Deserialize<Rpc>(line);
            if(msg!=null&&msg.id==id)return msg.result;
        }
    }
    static async Task<Result> Query(Process p){
        p.StandardInput.WriteLine(@"{""method"":""initialize"",""id"":1,""params"":{""clientInfo"":{""name"":""gpt_manager"",""version"":"""+version+@"""}}}");
        if(await Reply(p,1).ConfigureAwait(false)==null)throw new IOException();
        p.StandardInput.WriteLine(@"{""method"":""initialized""}");
        p.StandardInput.WriteLine(@"{""method"":""account/read"",""id"":3,""params"":{""refreshToken"":false}}");
        var identity=await Reply(p,3).ConfigureAwait(false);
        if(identity==null||identity.account==null||identity.account.type!="chatgpt")return identity;
        p.StandardInput.WriteLine(@"{""method"":""account/rateLimits/read"",""id"":2}");
        // An offline quota request should not discard an already verified identity.
        var limits=Reply(p,2);
        if(await Task.WhenAny(limits,Task.Delay(9000)).ConfigureAwait(false)==limits){
            var result=await limits.ConfigureAwait(false);
            identity.rateLimits=result==null?null:result.rateLimits;
        }
        return identity;
    }
    static async Task<Result> ReadLimits(string dir){
        using(var p=Process.Start(StartInfo(Cli(),dir,false))){
            p.BeginErrorReadLine();
            try{
                var query=Query(p);
                if(await Task.WhenAny(query,Task.Delay(15000)).ConfigureAwait(false)!=query)throw new TimeoutException();
                return await query.ConfigureAwait(false);
            }finally{
                if(!p.HasExited){p.StandardInput.Close();if(!p.WaitForExit(1200))p.Kill();}
            }
        }
    }
    string toggleFile=Path.Combine(root,"manual-only");
    bool Auto {get{return !File.Exists(toggleFile);}}
    Account Candidate(HashSet<string> fresh){
        if(external!=null)return null;
        var current=accounts.FirstOrDefault(a=>a.Id==active);
        return Due(current,fresh)?Best(accounts,fresh):null;
    }
    async void Poll(){
        FollowWindow(true);
        if(polling||editing||launching)return;
        var profiles=accounts.Where(a=>a.Desktop).ToArray();
        if(profiles.Length==0)return;
        bool repeatPoll=false;
        polling=true;
        try{
            int generation=launchGeneration;
            var sourceWindow=observed;
            var initialActive=active;
            var fresh=new HashSet<string>();
            notice.Text=Lang.Get("Проверяем лимиты Codex…");
            foreach(var a in profiles){
                if(!CanApply(generation,launchGeneration,launching,sourceWindow,observed)){repeatPoll=generation==launchGeneration;return;}
                if((DateTime.Now-a.Opened).TotalSeconds<9)continue;
                Result result=null;
                try{result=await Task.Run(()=>ReadLimits(Profile(a)));}
                catch(TimeoutException){Record(Lang.Get("Проверка"),a,Lang.Get("Время ожидания истекло"));}
                catch(Exception ex){Record(Lang.Get("Проверка"),a,ex.GetType().Name);}
                if(!CanApply(generation,launchGeneration,launching,sourceWindow,observed)){repeatPoll=generation==launchGeneration;return;}
                if(editing||!accounts.Contains(a))continue;
                if(ApplyResult(a,result)){fresh.Add(a.Id);UpdateAlerts(a);RecordUsage(a);}
            }
            if(!editing){Save();Draw();}
            if(launching)return;
            notice.Text=fresh.Count==profiles.Length?Lang.Get("Codex обновлён в ")+DateTime.Now.ToString("HH:mm"):
                Lang.Get("Codex обновлён для ")+fresh.Count+Lang.Get(" из ")+profiles.Length+Lang.Get(". Проверьте вход и подключение.");
            if(AutoReady&&!scanning&&!launching&&!editing&&initialActive==active){
                fresh.IntersectWith(Recent());
                var next=Candidate(fresh);
                if(next!=null){
                    var source=observed;
                    if(source==null)return;
                    var foreground=GetForegroundWindow();
                    var window=await Task.Run(()=>DetectWindow(source));
                    if(window!=source||source!=observed||generation!=launchGeneration||initialActive!=active||
                        GetForegroundWindow()!=foreground||!AutoReady||editing||launching||Candidate(fresh)!=next)return;
                    await Countdown(next,source,generation,initialActive,fresh);
                }
            }
        }catch(Exception e){notice.Text=e.Message;}
        finally{polling=false;if(repeatPoll&&!launching&&!editing)Poll();}
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [System.Runtime.InteropServices.DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr handle,out uint pid);
    static void TestWindows(){
        var w=new Window{Width=460,Height=280,Title=Lang.Get("GPT Manager · Проверка окон")};
        int pid=Process.GetCurrentProcess().Id;
        Exception error=null;
        w.Loaded+=async delegate{
            try{
                await Task.Delay(150);
                IntPtr handle=new System.Windows.Interop.WindowInteropHelper(w).Handle;
                Check(FindWindowFor(pid,false,true)==handle);
                Check(HasWindow(pid,true)&&!HasWindow(0,true));
                Check(DetectWindow(null,pid)!=null);
                Check(FindWindowFor(0,true)==IntPtr.Zero);
                w.WindowState=WindowState.Minimized;
                await Task.Delay(150);
                Check(IsIconic(handle)&&HasWindow(pid,true));
                Check(DetectWindow(null,pid)!=null);
                await Reveal(pid,false,true);
                Check(IsWindowVisible(handle)&&!IsIconic(handle));
                w.Hide();
                Check(FindWindowFor(pid,false,true)==IntPtr.Zero&&!HasWindow(pid,true));
                Check(DetectWindow(null,pid)==null);
                Check(FindWindowFor(pid,true,true)==handle);
                await Reveal(pid,true,true);
                Check(IsWindowVisible(handle));
                Check(!await Reveal(0,false,true));
                Check(await Task.Run(()=>Responsive(handle,pid)));
                // Stop pumping only this test window's queue while the worker probes it.
                var blocked=Task.Run(()=>Responsive(handle,pid));
                for(int i=0;i<200&&!blocked.IsCompleted;i++)System.Threading.Thread.Sleep(20);
                if(!blocked.IsCompleted||blocked.Result)throw new Exception("Test window did not time out");
                Check(await Task.Run(()=>Responsive(handle,pid)));
                var old=new Window{Width=390,Height=240,ShowActivated=false,ShowInTaskbar=false};
                old.Show();
                var other=new System.Windows.Interop.WindowInteropHelper(old).Handle;
                Check(!OwnedBy(other,0));
                Check(PostMessage(other,0x10,IntPtr.Zero,IntPtr.Zero));
                await Task.Delay(180);
                Check(!IsWindowVisible(other)&&IsWindowVisible(handle));
                var demo=new Manager();
                demo.accounts=new List<Account>{new Account{Name="Demo"}};
                try{
                    demo.ToggleMini();
                    Check(demo.mini!=null&&demo.mini.IsVisible&&demo.mini.ActualHeight>0);
                    demo.RefreshMini();
                    demo.ToggleMini();
                    Check(demo.mini==null);
                    demo.TestSearchKeys();
                }finally{demo.CloseMini();demo.Close();}
            }catch(Exception e){error=e;}
            finally{w.Close();}
        };
        new Application().Run(w);
        if(error!=null)throw error;
    }
    async Task TestDesktop(){
        Check(DesktopBinary(@"C:\WindowsApps\OpenAI.Codex_test\app\ChatGPT.exe"));
        Check(!DesktopBinary(@"C:\WindowsApps\OpenAI.Codex_test\app\resources\codex.exe"));
        Check(Mask("user@example.org")=="u***@example.org");
        Check(MatchesProfile("ChatGPT.exe --user-data-dir=\"C:\\User data\\desktop\" --disable-gpu",@"C:\User data"));
        Check(!MatchesProfile("ChatGPT.exe --user-data-dir=C:\\other\\desktop",@"C:\User data"));
        Check(!MatchesProfile("ChatGPT.exe --user-data-dir=C:\\dir\\desktop2",@"C:\dir"));
        Check(!MatchesProfile("ChatGPT.exe --type=renderer --user-data-dir=C:\\dir\\desktop",@"C:\dir"));
        Check(!Verified(new Account{DesktopPid=1,ProcessTicks=1},1));
        Check(!MatchesProfile("ChatGPT.exe --user-data-dir=C:\\dir\\desktop --user-data-dir=C:\\other\\desktop",@"C:\dir"));
        Check(MatchesProfile("ChatGPT.exe --user-data-dir \"C:\\My dir\\desktop\"",@"C:\My dir"));
        TestSwitching();TestSwitchingFailures();
        var d=Path.Combine(root,"probe");
        var info=StartInfo("chatgpt-desktop.exe",d,true);
        Check(info.Arguments.Contains("--disable-gpu")&&!StartInfo("ChatGPT.exe",d,true,false).Arguments.Contains("--disable-gpu"));
        Check(info.EnvironmentVariables["CODEX_HOME"]==Path.Combine(d,"codex"));
        Check(info.EnvironmentVariables["CODEX_ELECTRON_USER_DATA_PATH"]==Path.Combine(d,"desktop"));
        Check(info.Arguments.Contains(Path.Combine(d,"desktop")));
        var snapshot=new JavaScriptSerializer().Deserialize<Snapshot>(@"{""primary"":{""usedPercent"":100,""windowDurationMins"":300,""resetsAt"":2100000000},""secondary"":{""usedPercent"":21,""windowDurationMins"":10080}}");
        var a=accounts[0];var b=accounts[1];active=a.Id;
        a.Limits=ParseSnapshot(snapshot);
        Check(a.Limits.Count==2&&a.Limits[1].Left==79);
        snapshot.primary.usedPercent=99.5;b.Limits=ParseSnapshot(snapshot);
        var both=new HashSet<string>{a.Id,b.Id};
        Check(b.Limits[0].Value==1&&Candidate(both)==b&&Candidate(new HashSet<string>{a.Id})==null);
        a.Email=b.Email="duplicate@example.org";a.DetectedPlan=b.DetectedPlan="Plus";
        Check(Candidate(both)==null&&SharedLogin(b));
        a.Email=b.Email="";a.DetectedPlan=b.DetectedPlan="";
        b.Limits[0].Left=0;Check(Candidate(both)==null);
        a.Desktop=b.Desktop=true;b.Opened=DateTime.Now.AddMinutes(-1);
        Check(Previous()==b);
        var c=new Account();
        accounts.Add(c);
        strategy=1;Check(Rank(b)<Rank(c));
        strategy=3;Check(Rank(a)<Rank(b));
        strategy=Smart;accounts.Remove(c);
        a.Opened=DateTime.Now;
        Save();
        var restored=new Manager();
        Check(restored.active==""&&restored.Previous().Id==a.Id);
        restored.TestDetection();
        Check(ApplyResult(b,new Result{account=new Identity{type="chatgpt",planType="plus"},rateLimits=snapshot}));
        Check(b.Tariff=="Plus"&&b.Login=="Вход выполнен");
        Check(!ApplyResult(b,null)&&b.Limits.Count==2);
        Check(!ApplyResult(b,new Result())&&b.Login=="Нужен вход"&&b.Limits.Count==0);
        if(Environment.GetCommandLineArgs().Contains("--probe")){
            var empty=await ReadLimits(d).ConfigureAwait(false);
            Check(empty!=null&&empty.account==null);
        }
    }
}
