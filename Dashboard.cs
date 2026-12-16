using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Markup;
using System.Collections.Generic;

public partial class Manager {
    const string bg="#1D1D1D", panel="#252525", line="#303130", muted="#A4A5A1",
        ink="#EDECEA", ivory="#F3F1ED", red="#EF9A89", accent="#473923";
    const string swap="M3 8 H21 L16 3 M21 16 H3 L8 21";
    const string plus="M12 4 V20 M4 12 H20";
    const string pencil="M4 16 L16 4 Q18 2 20 4 Q22 6 20 8 L8 20 L3 21 Z M14 6 L18 10";
    const string clock="M12 2 A10 10 0 1 1 11.99 2 M12 6 V12 L16 14";
    const string arrow="M5 19 L19 5 M6 5 H19 V18";
    static Brush B(string s){
        var b=(Brush)new BrushConverter().ConvertFromString(s);
        b.Freeze();
        return b;
    }
    static readonly FontFamily InterfaceFont=new FontFamily("Calibri, Segoe UI");
    static TextBlock T(string s,double size=14,string c=ink,bool bold=false){
        var t=new TextBlock{Text=s,FontFamily=InterfaceFont,FontSize=size<=15?size+1.5:size+1,Foreground=B(c),
            FontWeight=bold&&size>=15?FontWeights.SemiBold:FontWeights.Normal,
            VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
        System.Windows.Documents.Typography.SetNumeralAlignment(t,FontNumeralAlignment.Tabular);
        return t;
    }
    static StackPanel Stack(params UIElement[] els){
        var p=new StackPanel();
        foreach(var el in els)p.Children.Add(el);
        return p;
    }
    static DockPanel Row(UIElement left,params UIElement[] right){
        var p=new DockPanel();
        foreach(var el in right.Reverse()){DockPanel.SetDock(el,Dock.Right);p.Children.Add(el);}
        p.Children.Add(left);
        return p;
    }
    static Border Wrap(UIElement child,string color,double radius,Thickness padding){
        return new Border{Child=child,Background=B(color),CornerRadius=new CornerRadius(radius),Padding=padding};
    }
    static Border Gap(UIElement child,double left=0,double top=0,double right=0,double bottom=0){
        return new Border{Child=child,Margin=new Thickness(left,top,right,bottom)};
    }
    static Viewbox Glyph(string data,string color,double size=16){
        var canvas=new Canvas{Width=24,Height=24};
        canvas.Children.Add(new System.Windows.Shapes.Path{Data=Geometry.Parse(data),Stroke=B(color),
            StrokeThickness=1.9,StrokeLineJoin=PenLineJoin.Round,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round});
        return new Viewbox{Width=size,Height=size,Child=canvas,VerticalAlignment=VerticalAlignment.Center};
    }
    static DockPanel WithIcon(string icon,UIElement label,string c=muted,int size=16){
        var p=new DockPanel();
        p.Children.Add(Gap(Glyph(icon,c,size),0,0,8));
        p.Children.Add(label);
        return p;
    }
    static readonly ControlTemplate buttonTemplate=(ControlTemplate)XamlReader.Parse(@"
      <ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Button'>
        <Border Background='{TemplateBinding Background}' CornerRadius='8' BorderThickness='1'
                BorderBrush='{TemplateBinding BorderBrush}' Padding='{TemplateBinding Padding}'>
          <ContentPresenter VerticalAlignment='Center' HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}'/>
        </Border>
        <ControlTemplate.Triggers>
          <Trigger Property='IsMouseOver' Value='True'><Setter Property='BorderBrush' Value='#D2B581'/></Trigger>
          <Trigger Property='IsKeyboardFocused' Value='True'><Setter Property='BorderBrush' Value='White'/></Trigger>
          <Trigger Property='IsPressed' Value='True'><Setter Property='Opacity' Value='0.72'/></Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate>");
    static Button Btn(string s,Action click,bool primary=false,string color=null,string icon=null,string tip=null,bool quiet=false){
        string fg=color??(primary?bg:ink);
        var b=new Button{HorizontalContentAlignment=HorizontalAlignment.Center,Foreground=B(fg),Background=B(primary?ivory:quiet?"Transparent":"#343534"),
            BorderBrush=Brushes.Transparent,Template=buttonTemplate,Cursor=System.Windows.Input.Cursors.Hand,
            VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(8,0,0,0),Height=primary?40:36,
            Padding=new Thickness(s==""?8:quiet?8:14,0,s==""?8:quiet?8:14,0)};
        UIElement label=T(s,14,fg,true);
        b.Content=icon==null?label:s==""?(UIElement)Glyph(icon,fg):WithIcon(icon,label,fg);
        if(!quiet){
            Brush original=null;
            b.MouseEnter+=delegate{original=b.Background;b.Background=primary?Blend("#FFFCF6","#EBDDC2"):Blend("#484943","#363734");};
            b.MouseLeave+=delegate{if(original!=null)b.Background=original;};
        }
        if(tip!=null)b.ToolTip=tip;
        System.Windows.Automation.AutomationProperties.SetName(b,s==""?tip:s);
        b.Click+=(o,e)=>{try{click();}catch(Exception x){MessageBox.Show(x.Message,"GPT Manager");}};
        return b;
    }
    DockPanel shell=new DockPanel();
    ScrollViewer scroll=new ScrollViewer();
    readonly List<Action> ticks=new List<Action>();
    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd,int attr,ref int value,int size);
    static void Theme(Window win){
        win.FontFamily=InterfaceFont;
        TextOptions.SetTextFormattingMode(win,TextFormattingMode.Ideal);
        TextOptions.SetTextRenderingMode(win,TextRenderingMode.Grayscale);
        win.SourceInitialized+=delegate{
            int dark=1;
            var handle=new System.Windows.Interop.WindowInteropHelper(win).Handle;
            DwmSetWindowAttribute(handle,20,ref dark,4);
        };
        win.Resources.Add(typeof(System.Windows.Controls.Primitives.ScrollBar),XamlReader.Parse(@"
          <Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='ScrollBar'>
            <Setter Property='Width' Value='10'/>
            <Setter Property='Template'>
              <Setter.Value><ControlTemplate TargetType='ScrollBar'>
                <Track Name='PART_Track' Orientation='Vertical' IsDirectionReversed='True'>
                  <Track.Thumb><Thumb Margin='2,4'>
                    <Thumb.Template><ControlTemplate TargetType='Thumb'>
                      <Border CornerRadius='3' Background='#525352'/>
                    </ControlTemplate></Thumb.Template>
                  </Thumb></Track.Thumb>
                </Track>
              </ControlTemplate></Setter.Value>
            </Setter>
          </Style>"));
    }
    const string sidebar="#171717",amber="#F1C16D",green="#83C7AA",soft="#BCBCB9";
    const string people="M9 3 A4 4 0 1 1 8.99 3 M2 21 V19 Q2 14 9 14 Q16 14 16 19 V21 M16 4 Q22 7 16 11 M18 14 Q23 15 22 21";
    const string graph="M3 20 H21 M5 15 V10 M12 15 V4 M19 15 V7";
    const string gear="M3 6 H8 M12 6 H21 M3 18 H14 M18 18 H21 M10 3 A3 3 0 1 1 9.99 3 M16 15 A3 3 0 1 1 15.99 15";
    const string info="M12 2 A10 10 0 1 1 11.99 2 M12 11 V17 M12 7 V7.5";
    const string backIcon="M4 10 L10 4 M4 10 L10 16 M4 10 H14 Q21 10 21 17 V19";
    const string cards="M6 17 L3 4 L15 1 L16 5 M9 7 H22 V23 H9 Z M15.5 11 L18 15 L15.5 19 L13 15 Z";
    int page;
    readonly StackPanel navigation=new StackPanel{Orientation=Orientation.Horizontal};
    static readonly string[] pages={"Аккаунты","Настройки","О приложении"};
    static readonly string[] symbols={people,gear,info};
    static readonly BitmapFrame[] marks=LoadMarks();
    static BitmapFrame[] LoadMarks(){
        using(var stream=typeof(Manager).Assembly.GetManifestResourceStream("GptManager.ico")){
            if(stream==null)return new BitmapFrame[0];
            return new IconBitmapDecoder(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad).Frames.ToArray();
        }
    }
    static Image Logo(int size){
        var img=new Image{Width=size,Height=size,Source=marks.OrderBy(f=>Math.Abs(f.PixelWidth-size*2)).FirstOrDefault()};
        RenderOptions.SetBitmapScalingMode(img,BitmapScalingMode.HighQuality);
        return img;
    }
    static Border Rule(){return new Border{Height=1,Background=B(line)};}
    static LinearGradientBrush Blend(string a,string b){
        return new LinearGradientBrush((Color)ColorConverter.ConvertFromString(a),(Color)ColorConverter.ConvertFromString(b),12);
    }
    static Grid Pair(UIElement a,UIElement b){
        var g=new Grid();g.ColumnDefinitions.Add(new ColumnDefinition());g.ColumnDefinitions.Add(new ColumnDefinition());
        var right=Gap(b,12);Grid.SetColumn(right,1);g.Children.Add(Gap(a,0,0,12));g.Children.Add(right);return g;
    }
    static Button ActionButton(string label,Action click,string icon,bool strong=false){
        var b=Btn(label,click,false,strong?ink:soft,icon);b.Margin=new Thickness(0);b.Height=38;
        b.BorderBrush=B(strong?"#484947":"#383938");
        if(strong)b.Background=Blend("#383938","#303231");
        return b;
    }
    TextBlock shortcut=T("",13,muted);
    void Layout(){
        Theme(this);Title="GPT Manager";Background=B(bg);
        Icon=marks.OrderByDescending(f=>f.PixelWidth).FirstOrDefault();
        Width=Math.Min(1060,SystemParameters.WorkArea.Width);Height=Math.Min(680,SystemParameters.WorkArea.Height);MinWidth=780;MinHeight=510;
        WindowStartupLocation=WindowStartupLocation.CenterScreen;UseLayoutRounding=true;
        WindowStyle=WindowStyle.None;
        System.Windows.Shell.WindowChrome.SetWindowChrome(this,new System.Windows.Shell.WindowChrome{
            CaptionHeight=52,ResizeBorderThickness=new Thickness(6),GlassFrameThickness=new Thickness(0),
            CornerRadius=new CornerRadius(10),UseAeroCaptionButtons=false});
        Content=shell;shell.Background=B(bg);
        var brand=new StackPanel{Orientation=Orientation.Horizontal};
        brand.Children.Add(Logo(32));brand.Children.Add(Gap(T("GPT Manager",17,ink,true),10));
        System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(navigation,true);
        var minimise=Btn("",()=>WindowState=WindowState.Minimized,false,muted,"M5 12 H19",Lang.Get("Свернуть"),true);
        var close=Btn("",Close,false,muted,"M7 7 L17 17 M17 7 L7 17",Lang.Get("Закрыть"),true);
        foreach(var b in new[]{minimise,close}){
            b.Margin=new Thickness(0);System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(b,true);
        }
        var header=Wrap(Row(brand,navigation,Gap(minimise,12),close),sidebar,0,new Thickness(24,0,10,0));
        header.Height=64;header.BorderBrush=B(line);header.BorderThickness=new Thickness(0,0,0,1);
        DockPanel.SetDock(header,Dock.Top);shell.Children.Add(header);
        DockPanel.SetDock(updateBanner,Dock.Top);shell.Children.Add(updateBanner);
        DockPanel.SetDock(countdownHost,Dock.Top);shell.Children.Add(countdownHost);
        var foot=Gap(Row(WithIcon(clock,notice),shortcut),28,12,28,18);

        DockPanel.SetDock(foot,Dock.Bottom);shell.Children.Add(foot);
        DockPanel.SetDock(settingsRail,Dock.Left);
        shell.Children.Add(settingsRail);
        scroll.SizeChanged+=delegate{Reflow();};
        scroll.Content=rows;scroll.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
        scroll.HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled;
        rows.Margin=new Thickness(28,24,28,6);shell.Children.Add(scroll);
    }
    void Navigate(int target){
        page=target;scroll.ScrollToTop();Draw();
    }
    void Tabs(){
        navigation.Children.Clear();
        for(int i=0;i<pages.Length;i++){
            int index=i;bool selected=i==page;
            var b=Btn(Lang.Get(pages[i]),()=>Navigate(index),false,selected?ink:soft,null,null,true);
            b.Content=WithIcon(symbols[i],T(Lang.Get(pages[i]),14,selected?ink:soft,selected),selected?gold:muted,17);
            b.Margin=new Thickness(0);b.Padding=new Thickness(17,0,17,0);b.Height=61;
            var wrap=Gap(b);
            if(selected){wrap.BorderBrush=B(gold);wrap.BorderThickness=new Thickness(0,0,0,2);}
            navigation.Children.Add(wrap);
        }
    }
    static Grid Meter(int n,string color){
        var g=new Grid{Height=12,Margin=new Thickness(0,8,0,0),ClipToBounds=true};
        for(int j=0;j<10;j++){
            g.ColumnDefinitions.Add(new ColumnDefinition());
            var stripe=new Grid{Background=B("#414342"),Margin=new Thickness(0,0,j==9?0:2,0)};
            double percent=Math.Max(0,Math.Min(10,n-10*j));
            stripe.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(percent,GridUnitType.Star)});
            stripe.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(10-percent,GridUnitType.Star)});
            stripe.Children.Add(new Border{Background=Blend(color,color==green?"#94CEB5":color==red?"#EAA08F":"#EAC58A")});
            Grid.SetColumn(stripe,j);g.Children.Add(stripe);
        }
        g.SizeChanged+=(o,e)=>g.Clip=new RectangleGeometry(new Rect(0,0,g.ActualWidth,g.ActualHeight),3,3);
        return g;
    }
    static TextBlock Paragraph(string text){
        var t=T(text,13,soft);t.TextWrapping=TextWrapping.Wrap;t.LineHeight=22;return t;
    }
    UIElement Callout(string text){
        var el=Gap(Paragraph(text),0,12,0,12);
        el.Padding=new Thickness(10,4,0,4);el.BorderBrush=B(gold);el.BorderThickness=new Thickness(2,0,0,0);return el;
    }
    void Flip(string fileName){
        if(File.Exists(fileName))File.Delete(fileName);else File.WriteAllText(fileName,"1");
        if(page!=1)Draw();
    }
    const string tick="M4 12 L10 18 L20 6",bolt="M14 2 L4 14 H11 L10 22 H9 L20 10 H13 Z";
    Grid grid;
    int columns;
    void Reflow(){
        if(grid==null)return;
        int n=Math.Max(1,Math.Min(5,(int)((scroll.ActualWidth-54)/290)));
        if(n==columns)return;
        columns=n;
        grid.ColumnDefinitions.Clear();grid.RowDefinitions.Clear();
        for(int i=0;i<n;i++)grid.ColumnDefinitions.Add(new ColumnDefinition());
        for(int i=0;i<grid.Children.Count;i++){
            if(i%n==0)grid.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            Grid.SetRow(grid.Children[i],i/n);Grid.SetColumn(grid.Children[i],i%n);
        }
    }
    static string Tint(int n){return n<0?muted:n<=20?red:n<=50?amber:green;}
    UIElement LimitBlock(Account a,Quota q){
        var period=ShortPeriod(q);
        var label=T(period=="неделя"?Lang.Get("Неделя"):period=="5 ч"?Lang.Get("5 часов"):period,13,soft);
        label.ToolTip=ShortPeriod(q);
        var amount=T(q.Value<0?"—":q.Value+"%",23,q.Value==0?red:ink,true);
        var meter=Meter(q.Value,Tint(q.Value));meter.Height=9;
        var time=T("",13,muted);
        Action update=()=>{
            time.Text=q.Expired?Lang.Get("Проверьте остаток"):q.Reset==default(DateTime)?Lang.Get("Сброс не указан"):
                Lang.Get("Сброс ")+(q.Reset.Date==DateTime.Today?Lang.Get("сегодня"):q.Reset.ToString("dd MMM",new System.Globalization.CultureInfo(Lang.English?"en-US":"ru-RU")))+Lang.Get(" в ")+q.Reset.ToString("HH:mm");
            time.ToolTip=q.Time()+Lang.Get("\nОбновлено ")+q.Updated.ToString(Lang.Get("dd.MM в HH:mm"));
        };
        update();ticks.Add(update);
        var block=Stack(Row(label,amount),meter,Gap(time,0,7));
        if(!q.Automatic){
            var edit=Btn(Lang.Get("Изменить"),()=>Limit(a,q),false,soft,pencil,null,true);
            var zero=Btn(Lang.Get("0% и перейти"),()=>{
                q.Left=0;if(q.Expired)q.Reset=default(DateTime);
                q.Updated=DateTime.Now;Save();Draw();var next=Next(a.Id);if(next!=null)Open(next);
            },false,soft,null,null,true);
            foreach(var button in new[]{edit,zero}){button.Margin=new Thickness(0);button.Padding=new Thickness(1);button.Height=30;}
            block.Children.Add(Pair(edit,zero));
        }
        return block;
    }
    UIElement Card(Account a){
        bool outside=a==external,current=outside||a.Id==active;
        var letter=T(System.Globalization.StringInfo.GetNextTextElement(CardName(a)).ToUpper(),17,current?gold:soft,true);
        letter.HorizontalAlignment=HorizontalAlignment.Center;
        var avatar=Wrap(letter,current?SelectedTone:"#383938",22,new Thickness(0));avatar.Width=avatar.Height=42;
        var title=T(GroupLabel(a),17,ink,true);title.ToolTip=GroupLabel(a);
        var meta=T(DisplayTariff(a)+(Private||a.Masked==""?"":" · "+a.Masked),13,muted);meta.ToolTip=DisplayTariff(a)+" · "+Lang.Get(a.Login);
        var identity=new DockPanel();identity.Children.Add(Gap(avatar,0,0,12));identity.Children.Add(Stack(title,Gap(meta,0,2)));
        var saved=outside?accounts.FirstOrDefault(x=>x.Id==active):a;
        var edit=Btn("",()=>Edit(saved),false,muted,pencil,Lang.Get("Изменить аккаунт"),true);
        var add=Btn("",()=>Limit(saved,null),false,muted,plus,Lang.Get("Добавить лимит чата"),true);
        foreach(var b in new[]{edit,add}){b.Margin=new Thickness(0);b.Padding=new Thickness(4);b.Height=30;}
        var body=Stack(saved==null?(UIElement)identity:Row(identity,edit,add),Gap(Rule(),0,19));
        if(outside)body.Children.Add(Gap(T(Lang.Get("Открыт вне менеджера"),13,gold,true),0,10));
        if(a.Unresponsive)body.Children.Add(Gap(T(Lang.Get("Окно не отвечает"),13,red,true),0,10));
        if(!outside&&(a.KeepOpen||a.SkipAuto))
            body.Children.Add(Gap(T(a.KeepOpen?(a.SkipAuto?Lang.Get("Защищён · Только вручную"):Lang.Get("Защищён от закрытия")):Lang.Get("Только вручную"),13,gold,true),0,10));
        if(SharedLogin(a))body.Children.Add(Gap(Hint(Lang.Get("Совпадают почта и тариф. Проверьте вход в ChatGPT.")),0,10));
        if(a.Desktop&&a.Login!="Вход выполнен"&&a.Login!="Не проверен")
            body.Children.Add(Gap(Paragraph(Lang.Get(a.Login)+(a.Login=="Ошибка связи"?Lang.Get(" · Данные могут устареть"):"")),0,10));
        if(!outside&&a.Limits.Count==0){
            body.Children.Add(Gap(Paragraph(a.Desktop?Lang.Get("После входа нажмите «Проверить». Здесь появятся остатки Codex и время сброса."):Lang.Get("Войдите в ChatGPT для Windows, чтобы увидеть лимиты Codex.")),0,20,0,18));
        }
        foreach(var q in a.Limits)body.Children.Add(Gap(LimitBlock(a,q),0,14));
        if(outside&&saved!=null)
            foreach(var q in saved.Limits.Where(x=>!x.Automatic))body.Children.Add(Gap(LimitBlock(saved,q),0,14));
        bool login=!a.Desktop||a.Login=="Нужен вход",zero=a.Remaining==-2;
        string caption=login?Lang.Get("Войти"):zero?Lang.Get("Лимит исчерпан"):current?Lang.Get("Текущий"):Lang.Get("Переключить");
        var open=Btn(caption,()=>Open(a),login||(!zero&&!current),login?null:zero?red:current?gold:null,
            login?arrow:zero?clock:current?tick:swap,Lang.Get("Открыть профиль «")+CardName(a)+"»",!login&&(current||zero));
        if(outside)open=Btn(a.Email==""?Lang.Get("Показать окно"):Lang.Get("Текущий · Показать"),FocusExternal,false,gold,tick,Lang.Get("Показать открытое окно Codex"),true);
        open.Margin=new Thickness(0,20,0,0);open.Height=38;
        var dock=new DockPanel();DockPanel.SetDock(open,Dock.Bottom);dock.Children.Add(open);dock.Children.Add(body);
        var card=Wrap(dock,panel,14,new Thickness(20));card.BorderBrush=B(current?gold:"#353635");card.BorderThickness=new Thickness(1);
        if(current)card.Background=Blend(SelectedTone,panel);
        Draggable(card,identity,a);
        return Gap(card,6,6,6,6);
    }
    int balanceFilter;
    static int BalanceGroup(Account a){
        int n=a.Remaining;
        return n==-2?2:n>0?1:3;
    }
    Account[] FilterAccounts(){
        var all=OrderedCards(DisplayAccounts(),searchText).ToArray();
        var counts=new int[]{all.Length,0,0,0};
        foreach(var a in all)counts[BalanceGroup(a)]++;
        if(counts[balanceFilter]==0)balanceFilter=0;
        string[] labels={"Все","С остатком","Исчерпан лимит","Неизвестно"};
        string[] indicators={gold,green,red,muted};
        var bar=new WrapPanel();
        for(int i=0;i<labels.Length;i++){
            int selected=i;
            bool chosen=i==balanceFilter;
            var title=Lang.Get(labels[i]);
            var button=Btn(title,()=>{balanceFilter=selected;expanded=null;Draw();},false,null,null,null,true);
            button.Content=Row(T(title,13,chosen?ink:soft,chosen),Gap(T(counts[i].ToString(),13,indicators[i],true),9));
            button.Height=30;button.Margin=new Thickness(0,0,6,0);
            if(chosen)button.Background=B(SelectedTone);
            button.IsEnabled=counts[i]!=0;
            if(!button.IsEnabled)button.Opacity=.6;
            bar.Children.Add(button);
        }
        rows.Children.Add(Gap(bar,0,12));
        return all.Where(a=>balanceFilter==0||BalanceGroup(a)==balanceFilter).ToArray();
    }
    void Overview(){
        var mode=!Auto?Lang.Get("Автопереход выключен"):AutoReady?Lang.Get("Автопереход включён"):Lang.Get("Автопереход на паузе");
        var status=Btn(mode,()=>Flip(toggleFile),false,soft,bolt,Lang.Get("Включить или выключить автопереход"),true);
        status.Content=WithIcon(bolt,T(mode,13,soft),AutoReady?gold:muted);
        var refresh=Btn("",Poll,false,soft,"M21 5 V11 H15 M20 10 A8 8 0 1 0 19 17",Lang.Get("Проверить лимиты"),true);
        var back=Btn("",Back,false,soft,backIcon,Lang.Get("Вернуться к предыдущему аккаунту"),true);
        back.IsEnabled=Previous()!=null;back.Opacity=back.IsEnabled?1:0.35;
        var add=Btn(Lang.Get("Добавить"),()=>Edit(null),false,ink,plus);
        if(accounts.Count==0&&external==null){
            if(Private)QuickTools();
            rows.Children.Add(Row(T(Lang.Get("Аккаунты"),25,ink,true),status));
            var intro=Stack(T(Lang.Get("Добавьте первый аккаунт"),20,ink,true),
                Gap(Paragraph(Lang.Get("Войдите в ChatGPT для Windows. После входа здесь появятся тариф, остаток Codex и время сброса.")),0,10,0,22));
            var start=Btn(Lang.Get("Добавить аккаунт"),()=>Edit(null),true,null,plus);start.Margin=new Thickness(0);start.HorizontalAlignment=HorizontalAlignment.Left;
            intro.Children.Add(start);
            intro.Children.Add(Gap(LanguageSelector(),0,16));
            intro.Children.Add(Hint(Lang.Get("Откройте настройки, чтобы выбрать язык, оформление и правила переключения.")));
            rows.Children.Add(Gap(Wrap(intro,panel,14,new Thickness(28)),0,20));return;
        }
        var view=Btn("",ToggleCompact,false,compactMode?gold:soft,compactMode?"M3 3 H10 V10 H3 Z M14 3 H21 V10 H14 Z M3 14 H10 V21 H3 Z M14 14 H21 V21 H14 Z":"M3 5 H21 M3 12 H21 M3 19 H21",compactMode?Lang.Get("Показать карточки"):Lang.Get("Компактный список"),true);
        rows.Children.Add(Row(T(Lang.Get("Аккаунты"),25,ink,true),status,back,refresh,view,add));
        RetryPanel();
        QuickTools();
        ProjectBar();
        var visible=FilterAccounts();
        if(compactMode){
            rows.Children.Add(Gap(CompactList(visible),0,10));
            return;
        }
        grid=new Grid{Margin=new Thickness(-6,5,-6,0)};columns=0;
        foreach(var a in visible)grid.Children.Add(Card(a));
        rows.Children.Add(grid);Reflow();
    }

    string state;
    string State(){
        return String.Join(",",DisplayAccounts().SelectMany(a=>a.Limits.Select(q=>q.Expired.ToString())));
    }
    void RefreshTimes(){

        if(pausedUntil!=default(DateTime)&&!Paused){pausedUntil=default(DateTime);Draw();return;}
        if(state!=State()){Draw();return;}
        foreach(var tick in ticks)tick();
    }
    void Draw(){
        SyncExternal();
        CountdownBar();RefreshMini();
        ticks.Clear();rows.Children.Clear();state=State();
        shortcut.Text=hot?Lang.Get("Ctrl + Alt + G    Следующий аккаунт"):Lang.Get("Сочетание Ctrl + Alt + G занято");
        Tabs();grid=null;
        if(page==0)Overview();
        settingsRail.Visibility=page==1?Visibility.Visible:Visibility.Collapsed;
        if(page==1)Preferences();
        if(page==2){
            rows.Children.Add(T(Lang.Get("О приложении"),25,ink,true));
            var brand=new DockPanel();brand.Children.Add(Gap(Logo(64),0,0,18));brand.Children.Add(Stack(T("GPT Manager",22,ink,true),T(Lang.Get("Версия ")+version+"   ·   Windows",14,muted)));
            var site=ActionButton(Lang.Get("Сайт проекта"),()=>OpenProjectSite(false),arrow,true);
            var report=ActionButton(Lang.Get("Сообщить об ошибке"),()=>OpenProjectSite(true),arrow);
            rows.Children.Add(Gap(SettingsPanel(Gap(Row(brand,site,Gap(report,8)),0,16,0,16)),0,16,0,18));
            rows.Children.Add(Paragraph(Lang.Get("У каждого аккаунта отдельное окно ChatGPT с Codex. Тариф и состояние входа сообщает Codex. При ошибке связи на экране остаются последние данные с отметкой времени.")));
            rows.Children.Add(Callout(Lang.Get("Лимиты обычного чата можно добавить вручную через «+» на карточке. Частота обновления Codex задаётся в настройках.")));
            rows.Children.Add(Paragraph(Lang.Get("Профили хранятся на этом компьютере. Удаление карточки оставляет данные входа на диске. Перед удалением выйдите из аккаунта в ChatGPT.")));
        }
        RefreshTimes();
    }
    static void OpenProjectSite(bool issue){
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
            "https://github.com/"+repo+(issue?"/issues/new":"")){UseShellExecute=true});
    }
    // Render synthetic fixtures only. Preview is reachable exclusively from --test.
    void Preview(){
        Check(marks.Any(x=>x.PixelWidth==16)&&marks.Any(x=>x.PixelWidth==256));
        hot=true;notice.Text=Lang.Get("Добавьте аккаунт");
        accounts.Clear();Draw();Capture("welcome",960,664);
        foreach(var name in new[]{Lang.Get("Рабочий"),Lang.Get("Личный"),Lang.Get("Для учёбы")}){
            var a=new Account{Desktop=true,Login="Вход выполнен",Name=name,Plan=accounts.Count==0?"Business":"Plus",Opened=DateTime.Now.AddMinutes(-accounts.Count*24)};
            a.Limits.Add(new Quota{Automatic=true,Label="Codex · 5 часов",Left=new[]{64,88,0}[accounts.Count],Reset=DateTime.Now.AddMinutes(85+accounts.Count*42),Updated=DateTime.Now});
            a.Limits.Add(new Quota{Automatic=true,Label="Codex · неделя",Left=new[]{42,75,28}[accounts.Count],Reset=DateTime.Now.AddDays(3+accounts.Count),Updated=DateTime.Now});
            accounts.Add(a);
        }
        projects.Items.Add(new Project{Id=Guid.NewGuid().ToString("N"),Folder=@"D:\Projects\Studio"});
        projects.Selected=projects.Items[0].Id;
        notice.Text=Lang.Get("Проверено в ")+DateTime.Now.ToString("HH:mm");active=accounts[0].Id;Draw();
        pending=accounts[1];secondsLeft=8;Draw();Capture("countdown",780,510);CancelPending();Draw();
        Capture("dashboard",1060,670);Capture("compact",780,510);
        failedProfile=accounts[0];switchIssue=SwitchIssue.Focus;Draw();Capture("retry",780,510);failedProfile=null;
        balanceFilter=2;Draw();Check(grid.Children.Count==1);
        balanceFilter=1;Draw();Check(grid.Children.Count==2);
        balanceFilter=3;Draw();Check(balanceFilter==0&&grid.Children.Count==3);
        Check(BalanceGroup(new Account())==3);
        PreviewAppearance();
        PreviewUsage(accounts[0]);
        SetMemory(SelectedProject,true);
        page=1;
        for(section=0;section<settingNames.Length;section++){
            Draw();Capture("settings-"+section,1000,620);Capture("settings-small-"+section,780,510);
            if(section==2){scroll.ScrollToEnd();Capture("backup",780,510);scroll.ScrollToTop();}
            if(section==5){
                ScrollToHistory();Capture("history",780,510);
                scroll.ScrollToTop();
            }
        }
        section=0;
        for(page=1;page<pages.Length;page++){Draw();Capture("page"+page,940,585);}
        Lang.English=true;
        foreach(var sample in accounts)sample.Name=Lang.Get(sample.Name);
        notice.Text=Lang.Get("Проверено в ")+DateTime.Now.ToString("HH:mm");
        updateStatus=Lang.Get("Автопроверка при запуске");
        page=0;Draw();Capture("en-dashboard",1060,670);
        compactMode=true;Draw();Capture("en-list",780,510);compactMode=false;
        failedProfile=accounts[0];switchIssue=SwitchIssue.Timeout;Draw();Capture("en-retry",780,510);failedProfile=null;
        page=2;Draw();Capture("en-about",780,510);
        page=1;
        for(section=0;section<settingNames.Length;section++){
            Draw();Capture("en-settings-"+section,780,510);
            if(section==2){scroll.ScrollToEnd();Capture("en-backup",780,510);scroll.ScrollToTop();}
            if(section==5){ScrollToHistory();Capture("en-history",780,510);scroll.ScrollToTop();}
        }
        Lang.English=false;page=section=0;
    }
    void Capture(string name,int width,int height){
        CaptureElement(shell,name,width,height);
    }
    void CaptureElement(FrameworkElement element,string name,int width,int height){
        TextOptions.SetTextFormattingMode(element,TextFormattingMode.Ideal);
        TextOptions.SetTextRenderingMode(element,TextRenderingMode.Grayscale);
        element.Measure(new Size(width,height));
        element.Arrange(new Rect(0,0,width,height));element.UpdateLayout();
        var image=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
        var bgLayer=new DrawingVisual();
        using(var dc=bgLayer.RenderOpen())dc.DrawRectangle(B(bg),null,new Rect(0,0,width,height));
        image.Render(bgLayer);image.Render(element);
        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(image));
        using(var stream=File.Create(Path.Combine(Path.GetTempPath(),"gpt-"+name+".png")))png.Save(stream);
    }
}
