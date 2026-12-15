using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

public partial class Manager {
    enum SwitchIssue { None, Start, Lookup, Missing, Focus, Timeout, Project, Folder, Save, WrongProfile }
    Account failedProfile;
    SwitchIssue switchIssue;
    bool retryProject;
    bool retryAutomatic,linkSent;
    Project sentProject;
    bool AutoReady {get{return Auto&&!Paused&&failedProfile==null;}}
    static bool HasWindow(int pid,bool test=false){return FindWindowFor(pid,false,test)!=IntPtr.Zero;}
    string diagnostic;
    static string Reason(SwitchIssue issue){
        switch(issue){
            case SwitchIssue.WrongProfile:return Lang.Get("Не удалось подтвердить профиль окна. Проверьте, что ChatGPT и менеджер запущены с одинаковыми правами.");
            case SwitchIssue.Lookup:return Lang.Get("Поиск окна занял слишком много времени. Повторите проверку.");
            case SwitchIssue.Missing:return Lang.Get("Окно не найдено. Проверьте, запущен ли ChatGPT в трее.");
            case SwitchIssue.Focus:return Lang.Get("Фокус изменился. Выберите окно ChatGPT или повторите переход.");
            case SwitchIssue.Timeout:return Lang.Get("Окно ChatGPT не отвечает. Подождите и повторите переход.");
            case SwitchIssue.Project:return Lang.Get("Codex не принял ссылку на проект.");
            case SwitchIssue.Folder:return Lang.Get("Папка проекта недоступна. Выберите другую папку в настройках.");
            case SwitchIssue.Save:return Lang.Get("Проверьте доступ на запись в папку менеджера.");
            default:return Lang.Get("Не удалось запустить ChatGPT. Проверьте установку и псевдоним chatgpt-desktop.exe.");
        }
    }
    static string Diagnosis(SwitchIssue issue,bool automatic,long ms){
        // Only fixed codes, version and timing. Never export exception text or process arguments.
        return "GPT Manager "+version+" | "+(automatic?"auto":"manual")+" | "+issue+" | "+ms+" ms";
    }
    void ShowFailure(Account a,SwitchIssue issue,bool automatic,bool project,long ms){
        failedProfile=a;switchIssue=issue;retryProject=project;retryAutomatic=automatic;
        diagnostic=Diagnosis(issue,automatic,ms);
        Record(Lang.Get("Открытие"),a,diagnostic);
        notice.Text=Reason(issue);
        Draw();
        if(page==0)scroll.ScrollToTop();
        if(tray!=null&&!IsActive&&!System.IO.File.Exists(silentFile)){
            try{tray.ShowBalloonTip(4500,"GPT Manager",Reason(issue),System.Windows.Forms.ToolTipIcon.Warning);}
            catch(InvalidOperationException){}
        }
    }
    void RetryPanel(){
        var target=failedProfile;
        if(target==null||!accounts.Contains(target))return;
        var retry=Btn(Lang.Get("Повторить"),()=>{
            if(target==failedProfile&&accounts.Contains(target))Open(target,retryAutomatic,retryProject);
        },false,gold);
        var copy=Btn("",()=>{
            Clipboard.SetText(diagnostic);
            notice.Text=Lang.Get("Диагностика скопирована");
        },false,soft,"M8 8 H20 V21 H8 Z M4 16 H3 V3 H15 V5",Lang.Get("Скопировать диагностику"),true);
        var dismiss=Btn("",()=>{failedProfile=null;notice.Text="";Draw();},false,muted,
            "M6 6 L18 18 M6 18 L18 6",Lang.Get("Закрыть"),true);
        var title=T(Lang.Get("Не удалось открыть «")+CardName(target)+"»",15,ink,true);
        var message=Stack(title,Gap(Hint(Reason(switchIssue)),0,4));
        if(Auto)message.Children.Add(Gap(Hint(Lang.Get("Автопереход приостановлен. Закройте сообщение, чтобы возобновить.")),0,4));
        rows.Children.Add(Gap(Wrap(Row(message,retry,copy,dismiss),panel,12,new Thickness(15,12,10,12)),0,12));
    }
    static bool FocusAllowed(IntPtr origin,IntPtr current,bool targetFocused){
        return current==IntPtr.Zero||origin==current||targetFocused;
    }
    static bool ChangedFocus(IntPtr origin,int pid){
        var current=GetForegroundWindow();
        return !FocusAllowed(origin,current,OwnedBy(current,pid));
    }
    static SwitchIssue WindowStateIssue(bool exists,bool focused,bool responds){
        if(!exists)return SwitchIssue.Missing;
        if(!focused)return SwitchIssue.Focus;
        return responds?SwitchIssue.None:SwitchIssue.Timeout;
    }
    static async Task<SwitchIssue> WaitForReady(int pid){
        int good=0;
        for(int i=0;i<8;i++){
            await Task.Delay(350);
            var h=FindWindowFor(pid,false);
            if(h==IntPtr.Zero)return SwitchIssue.Missing;
            if(!Focused(pid))return SwitchIssue.Focus;
            bool responds=await Task.Run(()=>Responsive(h,pid));
            var issue=WindowStateIssue(OwnedBy(h,pid)&&IsWindowVisible(h),Focused(pid),responds);
            if(issue==SwitchIssue.Focus||issue==SwitchIssue.Missing)return issue;
            good=responds?good+1:0;
            if(good==2)return SwitchIssue.None;
        }
        return SwitchIssue.Timeout;
    }
    static async Task<int> LookupProfile(string dir){
        var lookup=Task.Run(()=>Instance(dir));
        if(await Task.WhenAny(lookup,Task.Delay(3000))!=lookup)return -1;
        return await lookup;
    }
    static bool CanApply(int generation,int current,bool busy,DesktopWindow expected,DesktopWindow actual){
        return generation==current&&!busy&&expected==actual;
    }
    void TestSwitchingFailures(){
        var app=new Manager();
        var a=new Account{Name="test@example.org",Desktop=true};
        app.accounts.Add(a);
        Check(app.AutoReady);
        app.ShowFailure(a,SwitchIssue.Focus,true,false,42);
        Check(!app.AutoReady&&!app.diagnostic.Contains(a.Name)&&!System.IO.File.ReadAllText(app.journal).Contains(a.Name));
        app.failedProfile=null;Check(app.AutoReady);
        a.Limits.Add(new Quota{Automatic=true,Left=30});
        Check(!ApplyResult(a,null)&&a.Login=="Ошибка связи"&&a.Limits.Count==1);
        Check(WindowStateIssue(false,false,false)==SwitchIssue.Missing);
        Check(WindowStateIssue(true,false,true)==SwitchIssue.Focus);
        Check(WindowStateIssue(true,true,false)==SwitchIssue.Timeout);
        Check(WindowStateIssue(true,true,true)==SwitchIssue.None);
        Check(!FocusAllowed(new IntPtr(1),new IntPtr(2),false));
        Check(FocusAllowed(new IntPtr(1),new IntPtr(2),true));
        var window=new DesktopWindow{Pid=7,Started=100};
        Check(CanApply(1,1,false,window,window)&&!CanApply(1,2,false,window,window));
        Check(!CanApply(1,1,true,window,window)&&!CanApply(1,1,false,window,new DesktopWindow()));
        Check(Diagnosis(SwitchIssue.Focus,true,15)=="GPT Manager "+version+" | auto | Focus | 15 ms");
    }
}
