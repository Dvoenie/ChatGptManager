using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Collections.Generic;
using Forms=System.Windows.Forms;
using Microsoft.Win32;

public partial class Manager {
    static readonly string version=typeof(Manager).Assembly.GetName().Version.ToString(3);
    readonly DispatcherTimer monitor=new DispatcherTimer();
    int Interval=60, strategy;
    static readonly int[] periods={30,60,120,300};
    static readonly string[] strategies={"Больше остаток","По кругу","Ближайший сброс","Приоритет списка"};
    string settingsPath=Path.Combine(root,"preferences.txt");
    string trayFile=Path.Combine(root,"tray");
    string silentFile=Path.Combine(root,"silent");
    string journal=Path.Combine(root,"events.log");
    Forms.NotifyIcon tray;
    System.Drawing.Icon smallIcon;
    readonly Dictionary<string,int> bands=new Dictionary<string,int>();
    void LoadPreferences(){
        if(!File.Exists(settingsPath))return;
        var items=File.ReadAllLines(settingsPath);
        int n;
        if(items.Length>=2){
            if(int.TryParse(items[0],out n)&&periods.Contains(n))Interval=n;
            if(int.TryParse(items[1],out n)&&n>=0&&n<strategies.Length)strategy=n;
        }
    }
    void ChangePreference(bool period){
        if(period)Interval=periods[(Array.IndexOf(periods,Interval)+1)%periods.Length];
        else strategy=(strategy+1)%strategies.Length;
        File.WriteAllLines(settingsPath,new[]{Interval.ToString(),strategy.ToString()});
        monitor.Interval=TimeSpan.FromSeconds(Interval);
        Draw();
    }
    long Rank(Account a){
        if(strategy==1)return (accounts.IndexOf(a)-accounts.FindIndex(x=>x.Id==active)+accounts.Count)%Math.Max(1,accounts.Count);
        if(strategy==2)return a.Limits.Where(x=>x.Value>0&&x.Reset>DateTime.Now).Select(x=>x.Reset.Ticks).DefaultIfEmpty(long.MaxValue).Min();
        if(strategy==3)return accounts.IndexOf(a);
        return 0;
    }
    void Record(string action,Account a,string status){
        try{
            var lines=File.Exists(journal)?File.ReadAllLines(journal):new string[0];
            File.WriteAllLines(journal,lines.Skip(Math.Max(0,lines.Length-199)).Concat(new[]{
                DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")+"   "+action+"   #"+(accounts.IndexOf(a)+1)+"   "+status}));
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    void ShowManager(){
        Show();WindowState=WindowState.Normal;Activate();
    }
    void StartTray(){
        try{
            smallIcon=System.Drawing.Icon.ExtractAssociatedIcon(System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName);
            tray=new Forms.NotifyIcon{Icon=smallIcon,Text="GPT Manager",Visible=true};
            tray.DoubleClick+=delegate{ShowManager();};
            tray.ContextMenuStrip=new Forms.ContextMenuStrip();
            tray.ContextMenuStrip.Opening+=delegate{
                var menu=tray.ContextMenuStrip.Items;
                while(menu.Count>0)menu[0].Dispose();
                menu.Add("Открыть GPT Manager",null,(s,e)=>ShowManager());
                menu.Add("Следующий профиль",null,(s,e)=>Switch());
                foreach(var a in accounts)menu.Add((a.Id==active?"✓ ":"")+a.Name.Replace("&","&&"),null,(s,e)=>Open(a));
                menu.Add("Завершить работу",null,(s,e)=>Close());
            };
            StateChanged+=delegate{if(WindowState==WindowState.Minimized&&File.Exists(trayFile))Hide();};
            Closed+=delegate{tray.Visible=false;tray.ContextMenuStrip.Dispose();tray.Dispose();smallIcon.Dispose();};
        }catch(Exception){notice.Text="Значок в области уведомлений недоступен";}
    }
    void UpdateAlerts(Account a){
        int n=a.Limits.Where(x=>x.Automatic&&x.Value>=0).Select(x=>x.Value).DefaultIfEmpty(-1).Min();
        if(n<0)return;
        int level=n==0?0:n<=10?10:n<=20?20:100;
        int last;
        bool changed=bands.TryGetValue(a.Id,out last)&&last!=level;
        bands[a.Id]=level;
        if(a.Id==active&&tray!=null)tray.Text="GPT Manager · Codex "+n+"%";
        if(!changed||tray==null||File.Exists(silentFile))return;
        if(level<last||last==0)tray.ShowBalloonTip(4500,"GPT Manager",a.Name+" · Остаток Codex "+n+"%",Forms.ToolTipIcon.Info);
    }
    const string runKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
    bool Startup(){
        using(var key=Registry.CurrentUser.OpenSubKey(runKey))return key!=null&&key.GetValue("GptManager")!=null;
    }
    void ToggleStartup(){
        bool was=Startup();
        using(var key=Registry.CurrentUser.CreateSubKey(runKey)){
            if(was)key.DeleteValue("GptManager",false);
            else key.SetValue("GptManager","\""+System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName+"\"");
        }
        Draw();
    }
    void Preferences(){
        rows.Children.Add(Gap(Pair(ActionButton("Проверка каждые "+Interval+" с",()=>ChangePreference(true),clock),
            ActionButton(strategies[strategy],()=>ChangePreference(false),swap)),0,12,0,10));
        rows.Children.Add(Pair(Toggle("Программная отрисовка",Software,()=>Flip(gpuFile)),Toggle("Свернуть в трей",File.Exists(trayFile),()=>Flip(trayFile))));
        rows.Children.Add(Pair(Toggle("Уведомления о лимитах",!File.Exists(silentFile),()=>Flip(silentFile)),Toggle("Запуск с Windows",Startup(),ToggleStartup)));
        rows.Children.Add(Gap(Paragraph("Нажмите на интервал или способ выбора, чтобы изменить их. Отрисовка применяется при новом запуске профиля."),0,8));
        rows.Children.Add(Gap(ActionButton("Журнал переключений и ошибок",()=>{
            if(File.Exists(journal))System.Diagnostics.Process.Start("notepad.exe","\""+journal+"\"");
            else notice.Text="Журнал пока пуст";
        },clock),0,12));
    }
}
