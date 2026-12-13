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
    const int Smart=4;
    int Interval=60, strategy=Smart;
    static readonly int[] periods={30,60,120,300};
    static readonly string[] strategies={"Больше остатка","По кругу","Ближайший сброс","Приоритет списка","Умный выбор"};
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
    void SavePreference(int seconds,int choice){
        File.WriteAllLines(settingsPath,new[]{seconds.ToString(),choice.ToString()});
        Interval=seconds;
        strategy=choice;
        monitor.Interval=TimeSpan.FromSeconds(Interval);
    }
    Account Choose(IEnumerable<Account> eligible){
        if(strategy!=Smart)return eligible.OrderBy(a=>Rank(a)).ThenByDescending(a=>a.Remaining)
            .ThenBy(a=>a.Opened).FirstOrDefault();
        var now=DateTime.Now;
        return eligible.Select(a=>new {Account=a,Limits=a.Limits.Where(q=>q.Automatic).ToArray()})
            .OrderByDescending(x=>x.Limits.Length>0&&x.Limits.All(q=>q.Value>0))
            .ThenByDescending(x=>x.Account.Priority)
            .ThenByDescending(x=>x.Limits.Select(q=>q.Value).DefaultIfEmpty(-1).Min())
            .ThenByDescending(x=>x.Limits.Select(q=>q.Value).DefaultIfEmpty(-1).Average())
            .ThenBy(x=>x.Limits.Where(q=>q.Reset>now).Select(q=>q.Reset).DefaultIfEmpty(DateTime.MaxValue).Min())
            .ThenByDescending(x=>x.Account.Remaining).ThenBy(x=>x.Account.Opened)
            .Select(x=>x.Account).FirstOrDefault();
    }
    long Rank(Account a){
        if(strategy==1)return (accounts.FindIndex(x=>x.Id==a.Id)-accounts.FindIndex(x=>x.Id==active)+accounts.Count)%Math.Max(1,accounts.Count);
        if(strategy==2)return a.Limits.Where(x=>x.Value>0&&x.Reset>DateTime.Now).Select(x=>x.Reset.Ticks).DefaultIfEmpty(long.MaxValue).Min();
        if(strategy==3)return accounts.FindIndex(x=>x.Id==a.Id);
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
        CloseMini();
        Show();WindowState=WindowState.Normal;Activate();
    }
    void StartTray(){
        try{
            smallIcon=System.Drawing.Icon.ExtractAssociatedIcon(System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName);
            tray=new Forms.NotifyIcon{Icon=smallIcon,Text="GPT Manager",Visible=true};
            tray.MouseClick+=(s,e)=>{if(e.Button==Forms.MouseButtons.Left)ToggleMini();};
            tray.MouseDoubleClick+=(s,e)=>{if(e.Button==Forms.MouseButtons.Left)ShowManager();};
            tray.ContextMenuStrip=new Forms.ContextMenuStrip();
            tray.ContextMenuStrip.Opening+=delegate{
                CloseMini();
                var menu=tray.ContextMenuStrip.Items;
                while(menu.Count>0)menu[0].Dispose();
                menu.Add(Lang.Get("Открыть GPT Manager"),null,(s,e)=>ShowManager());
                menu.Add(Lang.Get("Следующий профиль"),null,(s,e)=>Switch());
                if(pending!=null)menu.Add(Lang.Get("Отменить и поставить на паузу на 15 минут"),null,(s,e)=>PauseFor(15));
                foreach(var a in OrderedCards(DisplayAccounts(),""))menu.Add((a==external||a.Id==active?"✓ ":"")+CardName(a).Replace("&","&&"),null,(s,e)=>{if(a==external)FocusExternal();else if(accounts.Contains(a))Open(a);});
                menu.Add(Lang.Get("Завершить работу"),null,(s,e)=>Close());
            };
            StateChanged+=delegate{if(WindowState==WindowState.Minimized&&File.Exists(trayFile))Hide();};
            Closed+=delegate{CloseMini();tray.Visible=false;tray.ContextMenuStrip.Dispose();tray.Dispose();smallIcon.Dispose();};
        }catch(Exception){notice.Text=Lang.Get("Значок в области уведомлений недоступен");}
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
        if(level<last||last==0)tray.ShowBalloonTip(4500,"GPT Manager",CardName(a)+Lang.Get(" · Остаток Codex ")+n+"%",Forms.ToolTipIcon.Info);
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
    }
    const string windowsIcon="M3 4 H10 V11 H3 Z M14 4 H21 V11 H14 Z M3 15 H10 V22 H3 Z M14 15 H21 V22 H14 Z";
    const string downloadIcon="M12 3 V15 M7 10 L12 15 L17 10 M3 15 V20 H21 V15";
    static readonly string[] settingNames={"Переключение","Лимиты Codex","Приложение","История","Общие проекты","Обновления","Статистика"};
    static readonly string[] settingIcons={swap,graph,windowsIcon,clock,folderIcon,downloadIcon,"M3 4 V20 H21 M6 14 L11 9 L15 12 L21 5"};
    readonly Border settingsRail=new Border{
        Width=218,Background=B("#191919"),Padding=new Thickness(14,24,14,0),
        BorderBrush=B(line),BorderThickness=new Thickness(0,0,1,0),Visibility=Visibility.Collapsed
    };
    int section;

    void Preferences(){
        var menu=Stack(Gap(T(Lang.Get("Настройки"),22,ink,true),12,0,0,18));
        foreach(int i in new[]{0,1,6,2,3,4,5}){
            int index=i;
            bool selected=i==section;
            var button=Btn(Lang.Get(settingNames[i]),()=>{
                section=index;
                scroll.ScrollToTop();
                Draw();
            },false,null,null,null,true);
            string color=selected?gold:soft;
            UIElement item=WithIcon(settingIcons[i],T(Lang.Get(settingNames[i]),14,color,selected),color,18);
            if(i==5){
                menu.Children.Add(Gap(Rule(),10,12,10,12));
                item=Row(item,T(version,12,selected?gold:muted));
            }
            button.Content=item;
            button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            button.Margin=new Thickness(0,0,0,4);
            button.Padding=new Thickness(11,0,11,0);
            button.Height=36;
            if(selected)button.Background=B(SelectedTone);
            menu.Children.Add(button);
        }
        settingsRail.Child=menu;
        switch(section){
            case 0: SwitchingSettings();break;
            case 1: LimitSettings();break;
            case 2: AppSettings();break;
            case 3: HistorySettings();break;
            case 4: ProjectSettings();break;
            case 5: UpdateSettings();break;
            case 6: UsageSettings();break;
        }
    }

    static Border SettingsPanel(params UIElement[] content){
        var box=Wrap(Stack(content),panel,12,new Thickness(18,2,18,2));
        box.BorderBrush=B("#353535");
        box.BorderThickness=new Thickness(1);
        return box;
    }
    void Heading(string label){
        rows.Children.Add(Gap(T(label,22,ink,true),0,0,0,14));
    }
    static TextBlock Hint(string text){
        var t=T(text,13,soft);
        t.TextWrapping=TextWrapping.Wrap;
        t.LineHeight=18;
        return t;
    }

    static readonly ControlTemplate switchTemplate=(ControlTemplate)System.Windows.Markup.XamlReader.Parse(@"
      <ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='CheckBox'>
        <Border Background='Transparent' Padding='0,12'>
          <DockPanel>
            <Border Name='track' DockPanel.Dock='Right' CornerRadius='11' Width='40' Height='22'
                    Margin='16,0,0,0' Background='#595A59' BorderThickness='1' BorderBrush='Transparent'>
              <Ellipse Name='thumb' Fill='#F3F1ED' Width='16' Height='16' Margin='2,0' HorizontalAlignment='Left'/>
            </Border>
            <ContentPresenter VerticalAlignment='Center'/>
          </DockPanel>
        </Border>
        <ControlTemplate.Triggers>
          <Trigger Property='IsChecked' Value='True'>
            <Setter TargetName='track' Property='Background' Value='{DynamicResource SelectionColor}'/>
            <Setter TargetName='thumb' Property='HorizontalAlignment' Value='Right'/>
            <Setter TargetName='thumb' Property='Fill' Value='#252525'/>
          </Trigger>
          <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='track' Property='BorderBrush' Value='#DFCA9E'/></Trigger>
          <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='track' Property='BorderBrush' Value='White'/></Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate>");

    CheckBox Setting(string title,string hint,bool enabled,Action change){
        var control=new CheckBox{Template=switchTemplate,IsChecked=enabled,Cursor=System.Windows.Input.Cursors.Hand,
            Content=Stack(T(title,15,ink,true),Gap(Hint(hint),0,4))};
        System.Windows.Automation.AutomationProperties.SetName(control,title);
        System.Windows.Automation.AutomationProperties.SetHelpText(control,hint);
        control.Click+=delegate{
            try{change();}
            catch(Exception e){control.IsChecked=!control.IsChecked;MessageBox.Show(this,e.Message,"GPT Manager");}
        };
        return control;
    }

    static readonly ControlTemplate choiceTemplate=(ControlTemplate)System.Windows.Markup.XamlReader.Parse(@"
      <ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='RadioButton'>
        <Border Name='box' Background='#252525' BorderBrush='#404040' BorderThickness='1'
                Padding='{TemplateBinding Padding}' CornerRadius='10'>
          <DockPanel>
            <Border Name='dot' DockPanel.Dock='Right' Width='16' Height='16' Margin='6,3,0,0'
                    VerticalAlignment='Top' BorderBrush='#777777' BorderThickness='1.5' CornerRadius='8'>
              <Ellipse Name='fill' Fill='Transparent' Margin='2.5'/>
            </Border>
            <ContentPresenter VerticalAlignment='Center' HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}'/>
          </DockPanel>
        </Border>
        <ControlTemplate.Triggers>
          <Trigger Property='Tag' Value='compact'><Setter TargetName='dot' Property='Visibility' Value='Collapsed'/></Trigger>
          <Trigger Property='IsChecked' Value='True'>
            <Setter TargetName='box' Property='Background' Value='{DynamicResource SelectionTone}'/>
            <Setter TargetName='box' Property='BorderBrush' Value='{DynamicResource SelectionColor}'/>
            <Setter TargetName='dot' Property='BorderBrush' Value='{DynamicResource SelectionColor}'/>
            <Setter TargetName='fill' Property='Fill' Value='{DynamicResource SelectionColor}'/>
            <Setter Property='Foreground' Value='{DynamicResource SelectionColor}'/>
          </Trigger>
          <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='box' Property='BorderBrush' Value='#DFCA9E'/></Trigger>
          <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='box' Property='BorderBrush' Value='White'/></Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate>");

    RadioButton Choice(string title,string hint,bool selected,Action select){
        bool compact=hint==null;
        var label=T(title,14,ink,true);
        label.ClearValue(TextBlock.ForegroundProperty);
        label.TextWrapping=TextWrapping.Wrap;
        var option=new RadioButton{IsChecked=selected,Template=choiceTemplate,Tag=compact?"compact":"full",
            Cursor=System.Windows.Input.Cursors.Hand,Foreground=B(ink),Padding=compact?new Thickness(4,10,4,10):new Thickness(14,10,14,10),
            HorizontalContentAlignment=compact?HorizontalAlignment.Center:HorizontalAlignment.Stretch,
            Content=compact?(UIElement)label:Stack(label,Gap(Hint(hint),0,5))};
        System.Windows.Automation.AutomationProperties.SetName(option,title);
        option.Checked+=delegate{
            try{select();}
            catch(Exception e){Draw();MessageBox.Show(this,e.Message,"GPT Manager");}
        };
        return option;
    }
    void TestPreferences(){
        var normal=new string[0];
        Check(!RequestAdmin(normal,false));
        Flip(AdminFile);
        Check(RequestAdmin(normal,false)&&!RequestAdmin(normal,true));
        Check(!RequestAdmin(new[]{"--test"},false)&&!RequestAdmin(new[]{"--updated"},false));
        Flip(AdminFile);
        Check(!RequestAdmin(normal,false));
        page=1;
        section=0;
        Draw();
        var choices=rows.Children.OfType<Grid>().Single();
        var options=choices.Children.OfType<RadioButton>().ToArray();
        Check(options.Length==strategies.Length&&options[Smart].IsChecked==true);
        options[2].IsChecked=true;
        Check(strategy==2&&options[Smart].IsChecked==false);
        section=1;
        Draw();
        var group=(StackPanel)((Border)rows.Children[1]).Child;
        var times=group.Children.OfType<System.Windows.Controls.Primitives.UniformGrid>().Single();
        ((RadioButton)times.Children[3]).IsChecked=true;
        var saved=new Manager();
        Check(saved.strategy==2&&saved.Interval==300&&monitor.Interval==TimeSpan.FromMinutes(5));
        SavePreference(60,Smart);
        section=page=0;
    }

    void SwitchingSettings(){
        Heading(Lang.Get("Переключение профилей"));
        rows.Children.Add(SettingsPanel(
            Setting(Lang.Get("Автопереход по порогу"),Lang.Get("Порог Codex задаётся в карточке профиля. По умолчанию 0%."),Auto,()=>Flip(toggleFile)),
            Rule(),
            Setting(Lang.Get("Закрывать другие окна ChatGPT"),Lang.Get("Только окна менеджера без защиты. Сначала сохраните работу."),CloseOthers,()=>Flip(keepFile)),
            Rule(),
            Setting(Lang.Get("Беречь задачи при автопереходе"),Lang.Get("Оставлять все окна открытыми. Состояние задач неизвестно."),ProtectAuto,()=>Flip(closeAutoFile))));
        rows.Children.Add(Gap(T(Lang.Get("Как выбирать следующий профиль"),17,ink,true),0,14,0,8));
        string[] hints={Lang.Get("По наименьшему из остатков"),Lang.Get("Следующий по списку"),Lang.Get("Лимит вернётся раньше"),Lang.Get("Первый доступный в списке"),Lang.Get("Сначала приоритет профиля, затем остатки Codex и ближайший сброс")};
        var choices=new Grid{Margin=new Thickness(-5,-5,-5,-5)};
        for(int i=0;i<2;i++)choices.ColumnDefinitions.Add(new ColumnDefinition());
        for(int i=0;i<3;i++)choices.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        for(int i=0;i<strategies.Length;i++){
            int index=i;
            var option=Choice(Lang.Get(strategies[i]),hints[i],strategy==i,()=>SavePreference(Interval,index));
            option.Margin=new Thickness(5);
            if(i==Smart)Grid.SetColumnSpan(option,2);
            else {Grid.SetRow(option,1+i/2);Grid.SetColumn(option,i%2);}
            option.TabIndex=i==Smart?0:i+1;
            choices.Children.Add(option);
        }
        rows.Children.Add(choices);
    }
    void LimitSettings(){
        Heading(Lang.Get("Лимиты Codex"));
        var periodsRow=new System.Windows.Controls.Primitives.UniformGrid{Rows=1,Margin=new Thickness(-4,14,-4,16)};
        foreach(int seconds in periods){
            var control=Choice(seconds<60?seconds+Lang.Get(" сек"):seconds/60+Lang.Get(" мин"),null,Interval==seconds,()=>SavePreference(seconds,strategy));
            control.Margin=new Thickness(4,0,4,0);
            periodsRow.Children.Add(control);
        }
        rows.Children.Add(SettingsPanel(Gap(T(Lang.Get("Частота проверки лимитов"),15,ink,true),0,14),
            Gap(Hint(Lang.Get("Менеджер проверяет все подключённые профили.")),0,4),periodsRow,Rule(),
            Setting(Lang.Get("Уведомления о лимитах"),Lang.Get("Показывать уведомления при остатке 20%, 10%, 0% и при восстановлении лимита."),!File.Exists(silentFile),()=>Flip(silentFile))));
        rows.Children.Add(Gap(WithIcon(info,Hint(Lang.Get("Для автоперехода нужны свежие данные обоих профилей. Профили с нулевым или неизвестным остатком пропускаются."))),0,18));
    }
    void AppSettings(){
        Heading(Lang.Get("Приложение"));
        AppearanceSettings();
        rows.Children.Add(Gap(SettingsPanel(Setting(Lang.Get("Скрывать имена и почту"),Lang.Get("Окно, мини-панель, трей и уведомления."),Private,TogglePrivacy)),0,0,0,12));
        rows.Children.Add(SettingsPanel(
            Setting(Lang.Get("Запуск с Windows"),Lang.Get("Открывать GPT Manager при входе в систему."),Startup(),ToggleStartup),Rule(),
            Setting(Lang.Get("Запускать от имени администратора"),Lang.Get("При следующем запуске Windows запросит подтверждение. Запущенные программы могут получить те же права."),File.Exists(AdminFile),()=>Flip(AdminFile)),Rule(),
            Setting(Lang.Get("Сворачивать в трей"),Lang.Get("При сворачивании скрывать окно с панели задач. Крестик завершает работу менеджера."),File.Exists(trayFile),()=>Flip(trayFile)),Rule(),
            Setting(Lang.Get("Программная отрисовка"),Lang.Get("Отключить графическое ускорение ChatGPT при следующем запуске профиля. Может помочь при зависаниях."),Software,()=>Flip(gpuFile))));
        BackupPanel();
    }
    void HistorySettings(){
        Heading(Lang.Get("История"));
        var open=ActionButton(Lang.Get("Открыть журнал"),()=>{
            if(File.Exists(journal))System.Diagnostics.Process.Start("notepad.exe","\""+journal+"\"");
            else notice.Text=Lang.Get("Журнал пока пуст");
        },arrow);
        rows.Children.Add(SettingsPanel(Gap(Row(Stack(T(Lang.Get("Журнал событий"),15,ink,true),
            Gap(Hint(Lang.Get("Последние 200 переключений и ошибок")),0,4)),Gap(open,12)),0,14,0,14)));
        rows.Children.Add(Gap(T(Lang.Get("Последние открытия"),17,ink,true),0,20,0,12));
        var list=new StackPanel();
        foreach(var a in accounts.Where(x=>x.Desktop&&x.Opened!=default(DateTime)).OrderByDescending(x=>x.Opened)){
            if(list.Children.Count>0)list.Children.Add(Rule());
            list.Children.Add(Gap(Row(Stack(T(CardName(a),14,ink,true),T(a.Opened.ToString("dd.MM.yyyy   HH:mm"),13,muted)),
                Btn(Lang.Get("Открыть"),()=>Open(a),false,ink,arrow)),0,10,0,10));
        }
        if(list.Children.Count==0)list.Children.Add(Gap(Hint(Lang.Get("Здесь появятся профили, которые вы открывали.")),0,16,0,16));
        rows.Children.Add(SettingsPanel(list));
    }
    void UpdateSettings(){
        Heading(Lang.Get("Обновления"));
        var check=ActionButton(checking?Lang.Get("Проверяем…"):Lang.Get("Проверить обновления"),()=>CheckUpdates(true),downloadIcon,true);
        check.IsEnabled=!checking;
        check.HorizontalAlignment=HorizontalAlignment.Left;
        var history=Btn(Lang.Get("История изменений"),ScrollToHistory,false,gold,null,null,true);
        rows.Children.Add(SettingsPanel(
            Gap(VersionSummary(),0,18,0,18),Rule(),
            Gap(T(Lang.Get("Автоматическое обновление"),15,ink,true),0,16),
            Gap(Hint(Lang.Get("При запуске или ручной проверке менеджер установит новую версию, если она доступна, и перезапустится. Настройки и профили сохранятся.")),0,6),
            Gap(Row(check,history),0,16,0,18)));
        ReleaseHistory();
    }
    UIElement VersionSummary(){
        var brand=new DockPanel();
        brand.Children.Add(Gap(Logo(48),0,0,14));
        brand.Children.Add(Stack(T("GPT Manager  ·  "+version,17,ink,true),Gap(Hint(updateStatus),0,4)));
        return brand;
    }
}
