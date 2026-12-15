using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Forms=System.Windows.Forms;

public partial class Manager {
    static readonly string[] colors={amber,"#85BEFF","#8BDAC8","#C3A6FF"};
    static readonly string[] tones={"#393126","#233448","#203C37","#372C48"};
    static readonly string[] colorNames={"Янтарь","Небо","Мята","Сирень"};
    int palette;
    string gold {get{return colors[palette];}}
    string SelectedTone {get{return tones[palette];}}
    bool compactMode;
    string expanded;
    string appearancePath=Path.Combine(root,"appearance.txt");

    void LoadAppearance(){
        int index;
        var lines=File.Exists(appearancePath)?File.ReadAllLines(appearancePath):new string[0];
        compactMode=lines.FirstOrDefault()=="list";
        SetPalette(int.TryParse(lines.ElementAtOrDefault(1),out index)&&index>=0&&index<colors.Length?index:0);
    }
    void SetPalette(int index){
        palette=index;
        Resources["SelectionColor"]=B(gold);
        Resources["SelectionTone"]=B(SelectedTone);
    }
    void SaveAppearance(bool compact,int index){
        File.WriteAllLines(appearancePath,new[]{compact?"list":"cards",index.ToString()});
        compactMode=compact;
        expanded=null;
        SetPalette(index);
        Draw();
    }
    void ToggleCompact(){SaveAppearance(!compactMode,palette);}
    void AppearanceSettings(){
        var swatches=new System.Windows.Controls.Primitives.UniformGrid{Rows=1};
        for(int i=0;i<colors.Length;i++){
            int index=i;
            var button=Btn(Lang.Get(colorNames[i]),()=>SaveAppearance(compactMode,index),false,colors[i],i==palette?tick:null);
            button.Background=B(tones[i]);button.Padding=new Thickness(3,0,3,0);
            button.Margin=new Thickness(2);
            if(i==palette)button.BorderBrush=B(colors[i]);
            swatches.Children.Add(button);
        }
        rows.Children.Add(Gap(SettingsPanel(LanguageSelector(),Rule(),Gap(T(Lang.Get("Цвет выделения"),15,ink,true),0,12),Gap(swatches,0,8,0,12),Rule(),
            Setting(Lang.Get("Компактный список"),Lang.Get("Показывать профили строками на вкладке «Аккаунты»."),compactMode,ToggleCompact)),0,0,0,12));
    }

    string ShortPeriod(Quota q){
        if(Private&&!q.Automatic)return Lang.Get("Вручную");
        return q.Automatic?Lang.Period(q.Label.StartsWith("Codex · ")?q.Label.Substring(8):q.Label):q.Label;
    }
    static string Balance(Quota q){return q.Value<0?"—":q.Value+"%";}
    string ShortStatus(Account a){
        if(SharedLogin(a))return Lang.Get("Одинаковый вход в нескольких профилях");
        if(a.Unresponsive)return Lang.Get("Окно не отвечает");
        if(a==external)return Lang.Get("Вне менеджера");
        if(a.Login=="Ошибка связи")return Lang.Get("Данные могут устареть");
        if(a.Login=="Нужен вход"||!a.Desktop)return Lang.Get("Нужен вход");
        if(a.Id==active)return Lang.Get("Текущий профиль");
        return a.SkipAuto?Lang.Get("Только вручную"):a.KeepOpen?Lang.Get("Защищён"):DisplayTariff(a);
    }
    string DisplayTariff(Account a){
        if(Private)return a.DetectedPlan;
        return a==external||a.Tariff=="Тариф не указан"?Lang.Get(a.Tariff):a.Tariff;
    }
    void SelectProfile(Account a){
        CloseMini();
        if(editing||launching)return;
        if(a==external)FocusExternal();
        else if(accounts.Contains(a))Open(a);
    }
    UIElement CompactList(IEnumerable<Account> visible){
        var list=new StackPanel();
        foreach(var a in visible){
            bool current=a==external||a.Id==active,details=expanded==a.Id;
            var name=T(GroupLabel(a),15,current?gold:ink,true);name.ToolTip=GroupLabel(a);
            var identity=Stack(name,Gap(T(ShortStatus(a),12,a.Unresponsive?red:muted),0,2));
            identity.Width=155;identity.VerticalAlignment=VerticalAlignment.Center;
            var limits=new WrapPanel{VerticalAlignment=VerticalAlignment.Center};
            foreach(var q in a.Limits){
                var bar=Meter(q.Value,Tint(q.Value));bar.Height=5;bar.Margin=new Thickness(0,5,0,0);
                var cell=Stack(Row(T(ShortPeriod(q),12,soft),T(Balance(q),14,Tint(q.Value),true)),bar);
                cell.Width=125;cell.Margin=new Thickness(6,4,12,4);cell.ToolTip=ShortPeriod(q)+" · "+q.Time();
                limits.Children.Add(cell);
            }
            if(a.Limits.Count==0)limits.Children.Add(T(Lang.Get("Нет данных"),13,muted));
            bool depleted=a.Remaining==-2;
            var open=Btn(a==external?Lang.Get("Показать"):!a.Desktop||a.Login=="Нужен вход"?Lang.Get("Войти"):depleted?Lang.Get("Лимит исчерпан"):current?Lang.Get("Текущий"):Lang.Get("Переключить"),
                ()=>SelectProfile(a),false,depleted?red:current?gold:ink,null,Lang.Get("Открыть профиль «")+CardName(a)+"»",current||depleted);
            var expand=Btn("",()=>{expanded=details?null:a.Id;Draw();},false,soft,
                details?"M5 15 L12 8 L19 15":"M5 9 L12 16 L19 9",details?Lang.Get("Скрыть подробности"):Lang.Get("Подробнее"),true);
            var content=new DockPanel();content.Children.Add(identity);content.Children.Add(limits);
            var row=Wrap(Row(content,open,expand),current?SelectedTone:panel,11,new Thickness(14,9,8,9));
            row.BorderBrush=B(current?gold:line);row.BorderThickness=new Thickness(1);
            Draggable(row,identity,a);
            list.Children.Add(Gap(row,0,0,0,7));
            if(details)list.Children.Add(Card(a));
        }
        return list;
    }

    Window mini;
    void CloseMini(){var popup=mini;mini=null;if(popup!=null)popup.Close();}
    void RefreshMini(){if(mini!=null)mini.Content=MiniContent();}
    FrameworkElement MiniContent(){
        var panelBody=new DockPanel{Margin=new Thickness(14)};
        var manager=Btn("",ShowManager,false,soft,arrow,Lang.Get("Открыть GPT Manager"),true);
        var title=Row(WithIcon(swap,T(Lang.Get("Профили"),17,ink,true),gold),manager);
        DockPanel.SetDock(title,Dock.Top);panelBody.Children.Add(title);
        var next=ActionButton(Lang.Get("Следующий профиль"),()=>{CloseMini();Switch();},swap,true);
        next.IsEnabled=Next()!=null&&!launching&&!editing;
        if(!next.IsEnabled)next.Opacity=0.5;
        var footer=Gap(next,0,10);DockPanel.SetDock(footer,Dock.Bottom);panelBody.Children.Add(footer);
        var profiles=new StackPanel();
        foreach(var a in OrderedCards(DisplayAccounts(),"")){
            bool current=a==external||a.Id==active;
            var button=Btn(CardName(a),()=>SelectProfile(a),false,null,null,CardName(a),true);
            button.Height=Double.NaN;button.Margin=new Thickness(0,6,0,0);
            button.Padding=new Thickness(11,9,11,9);button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            button.Background=B(current?SelectedTone:panel);button.IsEnabled=!launching&&!editing;
            var status=T(ShortStatus(a),12,a.Unresponsive?red:muted);
            status.MaxWidth=148;
            var info=Stack(Row(T(CardName(a),15,current?gold:ink,true),Gap(status,6)));
            var limits=new WrapPanel();
            foreach(var q in a.Limits){
                var amount=T(ShortPeriod(q)+"  "+Balance(q),13,Tint(q.Value),true);
                amount.MaxWidth=240;amount.ToolTip=ShortPeriod(q)+" · "+q.Time();
                limits.Children.Add(Gap(amount,0,5,16));
            }
            if(a.Limits.Count==0)limits.Children.Add(Gap(T(Lang.Get("Нет данных о лимитах"),12,muted),0,4));
            info.Children.Add(limits);
            button.Content=info;
            profiles.Children.Add(button);
        }
        if(profiles.Children.Count==0)profiles.Children.Add(Gap(Hint(Lang.Get("Откройте менеджер, чтобы добавить профиль.")),0,12));
        panelBody.Children.Add(new ScrollViewer{Content=profiles,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
        return panelBody;
    }
    void ToggleMini(){
        if(mini!=null){CloseMini();return;}
        if(editing)return;
        var cursor=Forms.Cursor.Position;
        var area=Forms.Screen.FromPoint(cursor).WorkingArea;
        var popup=new Window{Title="GPT Manager",ShowInTaskbar=false,WindowStyle=WindowStyle.None,
            ResizeMode=ResizeMode.NoResize,Topmost=true,Background=B(bg),FontFamily=FontFamily,
            SizeToContent=SizeToContent.Height,Width=350,Content=MiniContent(),UseLayoutRounding=true};
        Theme(popup);
        popup.SourceInitialized+=delegate{
            var transform=PresentationSource.FromVisual(popup).CompositionTarget.TransformFromDevice;
            popup.MaxHeight=Math.Min(470,area.Height*transform.M22-16);
            popup.MaxWidth=area.Width*transform.M11-16;
        };
        popup.SizeChanged+=delegate{
            var source=PresentationSource.FromVisual(popup);
            if(source==null)return;
            var scale=source.CompositionTarget.TransformFromDevice;
            popup.Left=Math.Max(area.Left*scale.M11+8,Math.Min(cursor.X*scale.M11-popup.ActualWidth/2,area.Right*scale.M11-popup.ActualWidth-8));
            popup.Top=Math.Max(area.Top*scale.M22+8,Math.Min(cursor.Y*scale.M22-popup.ActualHeight-8,area.Bottom*scale.M22-popup.ActualHeight-8));
        };
        popup.Closed+=delegate{mini=null;};
        popup.Deactivated+=delegate{if(mini==popup)CloseMini();};
        popup.PreviewKeyDown+=(s,e)=>{if(e.Key==System.Windows.Input.Key.Escape)CloseMini();};
        mini=popup;popup.Show();popup.Activate();
    }

    class ReleaseNote {
        public Version Number;
        public List<string> Lines=new List<string>();
    }
    static List<ReleaseNote> ReadNotes(bool english){
        var notes=new List<ReleaseNote>();
        string prefix=english?"## What's new in version ":"## Что нового в версии ";
        using(var reader=new StreamReader(typeof(Manager).Assembly.GetManifestResourceStream(english?"RELEASE.en.md":"RELEASE.md"))){
            ReleaseNote current=null;
            string line;
            while((line=reader.ReadLine())!=null){
                line=line.Trim();
                if(line.StartsWith("## ")){
                    Version number;
                    current=null;
                    if(line.StartsWith(prefix)&&Version.TryParse(line.Substring(prefix.Length),out number)){
                        current=new ReleaseNote{Number=number};
                        notes.Add(current);
                    }
                }else if(current!=null&&line.Length>0)current.Lines.Add(line.StartsWith("- ")?line.Substring(2):line);
            }
        }
        return notes;
    }
    static readonly List<ReleaseNote> russianNotes=ReadNotes(false),englishNotes=ReadNotes(true);
    static List<ReleaseNote> notes {get{return Lang.English?englishNotes:russianNotes;}}
    FrameworkElement historyHeading;
    void ScrollToHistory(){
        scroll.ScrollToVerticalOffset(historyHeading.TranslatePoint(new Point(),rows).Y+rows.Margin.Top-16);
    }
    void ReleaseHistory(){
        historyHeading=T(Lang.Get("История изменений"),18,ink,true);
        rows.Children.Add(Gap(historyHeading,0,20,0,10));
        var installed=new Version(version);
        foreach(var note in notes){
            string badge=note.Number>installed?Lang.Get("В разработке"):note.Number==installed?Lang.Get("Установлена"):"";
            var list=Stack(Gap(Row(T(Lang.Get("Версия ")+note.Number,16,ink,true),T(badge,13,gold,true)),0,12,0,2));
            foreach(string text in note.Lines){
                var item=new DockPanel();
                var bullet=T("•",15,gold,true);bullet.VerticalAlignment=VerticalAlignment.Top;
                item.Children.Add(Gap(bullet,0,0,10));
                item.Children.Add(Hint(text));
                list.Children.Add(Gap(item,0,7));
            }
            rows.Children.Add(Gap(SettingsPanel(Gap(list,0,0,0,14)),0,0,0,10));
        }
    }

    void TestAppearance(){
        Check(notes.Any(n=>n.Number==new Version(version))&&notes.All(n=>n.Lines.Count>0));
        Check(notes.Select(n=>n.Number).Distinct().Count()==notes.Count);
        Check(russianNotes.Select(n=>n.Number).SequenceEqual(englishNotes.Select(n=>n.Number))&&englishNotes.All(n=>n.Lines.Count>0));
        Check(!compactMode&&palette==0);
        SaveAppearance(true,1);
        var saved=new Manager();
        Check(saved.compactMode&&saved.palette==1&&Tint(34)==amber);
        SaveAppearance(false,0);
        Check(Balance(new Quota{Left=0})=="0%"&&Balance(new Quota())=="—");
    }
    void PreviewAppearance(){
        compactMode=true;SetPalette(1);Draw();
        Capture("list",780,510);
        CaptureElement(MiniContent(),"mini",350,340);
        expanded=accounts[0].Id;Draw();Capture("details",780,510);
        expanded=null;compactMode=false;SetPalette(0);
    }
}
