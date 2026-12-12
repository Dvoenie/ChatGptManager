using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;

public partial class Manager {
    public static class Concepts {
        static readonly string[] tabs={"Аккаунты","Настройки","О приложении"};
        static readonly string[] icons={people,gear,info};
        static readonly string[] names={"Рабочий","Личный","Для учёбы"};
        static readonly string[] plans={"Business","Plus","Plus"};
        static readonly int[] hours={64,88,0},week={42,75,28};
        static readonly string[] today={"20:45","22:10","19:52"},dates={"15 дек","17 дек","14 дек"};
        static int layout,tab,selected;
        static bool auto=true,single=true;
        static Window win;
        const string tick="M4 12 L10 18 L20 6",bolt="M14 2 L4 14 H11 L10 22 L20 10 H13 Z";
        static string Tint(int n){return n<=20?red:n<=50?gold:green;}
        static Border Surface(UIElement el,int pad=20,bool highlight=false){
            var b=Wrap(el,panel,14,new Thickness(pad));b.BorderBrush=B(highlight?"#806B47":"#353635");b.BorderThickness=new Thickness(1);
            if(highlight)b.Background=Blend("#302C25","#252525");return b;
        }
        static UIElement Badge(int i){
            var text=T(names[i].Substring(0,1),17,i==selected?gold:soft,true);
            text.HorizontalAlignment=HorizontalAlignment.Center;
            var avatar=Wrap(text,i==selected?"#51422C":"#383938",22,new Thickness(0));
            avatar.Width=avatar.Height=42;avatar.VerticalAlignment=VerticalAlignment.Center;return avatar;
        }
        static UIElement Identity(int i){
            var p=new DockPanel{VerticalAlignment=VerticalAlignment.Center};
            p.Children.Add(Gap(Badge(i),0,0,12));
            p.Children.Add(Stack(T(names[i],17,ink,true),Gap(T(plans[i],13,muted),0,2)));return p;
        }
        static UIElement LogoMark(){
            return WithIcon(cards,T("GPT Manager",17,ink,true),gold,23);
        }
        static Button Click(string label,Action action,string icon=null,bool strong=false){
            var b=Btn(label,action,strong,null,icon);
            b.Margin=new Thickness(0);b.Height=38;b.BorderBrush=B(strong?ivory:"#414240");
            return b;
        }
        static Button OpenButton(int i,bool big=false){
            bool current=i==selected;
            var b=Click(current?"Текущий":hours[i]==0?"Лимит исчерпан":"Переключить",()=>{selected=i;Render();},current?tick:hours[i]==0?clock:swap,big&&!current&&hours[i]>0);
            if(current||hours[i]==0){
                b.IsEnabled=false;b.Background=Brushes.Transparent;b.BorderBrush=Brushes.Transparent;
                var c=current?gold:red;
                b.Content=WithIcon(current?tick:clock,T(current?"Текущий":"Лимит исчерпан",14,c,true),c);
            }
            return b;
        }
        static UIElement Nav(){
            var p=new StackPanel{Orientation=layout==1?Orientation.Vertical:Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
            for(int j=0;j<3;j++){
                int k=j;bool active=k==tab;
                var b=Btn(tabs[k],()=>{tab=k;Render();},false,null,null,null,true);
                b.Content=WithIcon(icons[k],T(tabs[k],14,active?ink:soft,active),active?gold:muted,17);
                b.HorizontalContentAlignment=HorizontalAlignment.Left;
                b.Height=layout==0?62:42;b.Padding=new Thickness(layout==1?13:19,0,19,0);
                b.Margin=new Thickness(0,0,0,layout==1?6:0);
                if(active&&layout!=0){
                    b.Background=Blend(layout==1?"#333432":"#49402F",layout==1?"#292A29":"#36322A");
                    b.BorderBrush=B(layout==1?"#424341":"#6C5A3D");
                }
                var border=Gap(b);
                if(active&&layout==0){
                    border.BorderBrush=B(gold);border.BorderThickness=new Thickness(0,0,0,2);
                }
                p.Children.Add(border);
            }
            return p;
        }
        static UIElement Readout(int i,bool weekly,bool caption){
            int n=weekly?week[i]:hours[i];
            var bar=Meter(n,Tint(n));bar.Height=9;
            var p=Stack(Row(T(weekly?"Неделя":"5 часов",13,soft),T(n+"%",caption?23:16,n==0?red:ink,true)),bar);
            if(caption)p.Children.Add(Gap(T("Сброс "+(weekly?dates[i]:"сегодня в "+today[i]),13,muted),0,7));
            else p.Children.Add(Gap(T("Сброс "+(weekly?dates[i]:"в "+today[i]),12,muted),0,5));
            return p;
        }
        static UIElement AutoStatus(){
            return WithIcon(bolt,T(auto?"Автопереход включён":"Автопереход выключен",13,soft),auto?gold:muted);
        }
        static UIElement Overview(){
            var p=Stack();
            if(layout!=2)p.Children.Add(Row(T("Аккаунты",25,ink,true),AutoStatus()));
            if(layout==0){
                var cardsGrid=new UniformGrid{Rows=1,Columns=3};
                for(int i=0;i<3;i++){
                    var body=Stack(Identity(i),Gap(Rule(),0,19,0,14),Readout(i,false,true),Gap(Readout(i,true,true),0,18),Gap(OpenButton(i,true),0,21));
                    cardsGrid.Children.Add(Gap(Surface(body,20,i==selected),i==0?0:6,0,i==2?0:6));
                }
                p.Children.Add(Gap(cardsGrid,0,22));
                p.Children.Add(Gap(Row(WithIcon(clock,T("Проверено в 19:25",13,muted)),T("Ctrl + Alt + G    Следующий аккаунт",13,muted)),0,20));
            }else if(layout==1){
                p.Children.Add(Gap(T("Остаток лимитов Codex",14,muted),0,6,0,12));
                for(int i=0;i<3;i++){
                    var status=OpenButton(i);status.Width=166;
                    var id=Gap(Identity(i));id.Width=166;DockPanel.SetDock(id,Dock.Left);
                    var row=new DockPanel();row.Children.Add(id);
                    var a=Gap(status,18);DockPanel.SetDock(a,Dock.Right);row.Children.Add(a);
                    row.Children.Add(Pair(Readout(i,false,false),Readout(i,true,false)));
                    p.Children.Add(Gap(Surface(row,16,i==selected),0,10));
                }
                p.Children.Add(Gap(Row(WithIcon(clock,T("Проверено в 19:25",13,muted)),T("Ctrl + Alt + G    Переключить",13,soft)),0,20));
            }else{
                var active=Stack(Row(Identity(selected),WithIcon(tick,T("Текущий аккаунт",13,gold,true),gold)),Gap(Rule(),0,16,0,12),
                    Pair(Readout(selected,false,true),Readout(selected,true,true)));
                p.Children.Add(Surface(active,20,true));
                p.Children.Add(Gap(Row(T("Другие аккаунты",17,ink,true),AutoStatus()),0,20,0,4));
                for(int i=0;i<3;i++){
                    if(i==selected)continue;
                    var button=OpenButton(i);button.Width=168;
                    var balance=Gap(T(hours[i]+"% за 5 ч     ·     "+week[i]+"% за неделю",14,hours[i]==0?red:soft),0,0,32);
                    p.Children.Add(Gap(Row(Identity(i),balance,button),0,12,0,12));
                    if(i!=(selected==2?1:2))p.Children.Add(Rule());
                }
            }
            return p;
        }
        static Button Setting(string title,bool value,Action toggle){
            var b=Click(value?"Включено":"Выключено",()=>{toggle();Render();});
            b.Content=Row(T(title,15,ink,true),WithIcon(value?tick:"M5 12 H19",T(value?"Включено":"Выключено",14,value?gold:soft),value?gold:soft));
            b.HorizontalContentAlignment=HorizontalAlignment.Stretch;b.Height=56;b.Background=B(panel);return b;
        }
        static UIElement ContentForTab(){
            if(tab==0)return Overview();
            if(tab==1)return Stack(T(tabs[1],25,ink,true),Gap(Setting("Автопереход при 0%",auto,()=>auto=!auto),0,24),
                Gap(Setting("Одно окно",single,()=>single=!single),0,12),
                Gap(Paragraph("В режиме «Одно окно» менеджер сворачивает другие профили после перехода."),0,15),
                Gap(Rule(),0,22,0,18),Row(T("Следующий аккаунт",14,soft),T("Ctrl + Alt + G",14,gold,true)));
            return Stack(T(tabs[2],25,ink,true),Gap(Surface(Stack(LogoMark(),Gap(Paragraph("Менеджер профилей ChatGPT и лимитов Codex для Windows."),0,16),
                Gap(Rule(),0,20,0,20),T("Интерактивный макет",15,gold,true),Gap(Paragraph("Данные вымышлены. Переключение профилей и настройки действуют только в этом окне."),0,6))),0,24));
        }
        static DockPanel Screen(){
            var root=new DockPanel{Background=B(bg),Width=940,Height=550,UseLayoutRounding=true};
            TextOptions.SetTextFormattingMode(root,TextFormattingMode.Display);
            var head=Wrap(Row(LogoMark(),layout==0?Nav():(UIElement)WithIcon(clock,T("Местное время   19:25",13,muted))),sidebar,0,new Thickness(24,0,24,0));
            head.Height=64;head.BorderBrush=B(line);head.BorderThickness=new Thickness(0,0,0,1);DockPanel.SetDock(head,Dock.Top);root.Children.Add(head);
            if(layout==1){
                var rail=Wrap(Nav(),sidebar,0,new Thickness(12,22,12,12));
                rail.Width=202;rail.BorderBrush=B(line);rail.BorderThickness=new Thickness(0,0,1,0);
                var nav=rail.Child as FrameworkElement;nav.VerticalAlignment=VerticalAlignment.Top;
                DockPanel.SetDock(rail,Dock.Left);root.Children.Add(rail);
            }else if(layout==2){
                var nav=Wrap(Nav(),sidebar,14,new Thickness(5));nav.HorizontalAlignment=HorizontalAlignment.Center;
                nav.BorderBrush=B("#393A39");nav.BorderThickness=new Thickness(1);nav.Margin=new Thickness(0,0,0,17);
                DockPanel.SetDock(nav,Dock.Bottom);root.Children.Add(nav);
            }
            root.Children.Add(Gap(ContentForTab(),layout==2?42:28,layout==2?20:26,layout==2?42:28));return root;
        }
        static void Render(){
            var frame=new DockPanel();
            var options=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center};
            string[] labels={"1   Сверху","2   Слева","3   Снизу"};
            for(int j=0;j<3;j++){
                int id=j;
                options.Children.Add(Btn(labels[id],()=>{layout=id;Render();},id==layout));
            }
            var control=Wrap(options,"#101010",0,new Thickness(12));
            DockPanel.SetDock(control,Dock.Top);frame.Children.Add(control);
            frame.Children.Add(new Viewbox{Child=Screen(),Stretch=Stretch.Uniform});win.Content=frame;
        }
        [STAThread] public static void Main(string[] args){
            var app=new Application();
            if(args.Length==1&&args[0]=="--render"){
                for(layout=0;layout<3;layout++){
                    for(tab=0;tab<3;tab++){
                        var view=Screen();view.Measure(new Size(940,550));view.Arrange(new Rect(0,0,940,550));view.UpdateLayout();
                        var img=new RenderTargetBitmap(940,550,96,96,PixelFormats.Pbgra32);
                        img.Render(view);
                        if(tab!=0)continue;
                        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(img));
                        using(var f=File.Create("docs/concepts/"+(layout+1)+".png"))png.Save(f);
                    }
                }
                return;
            }
            win=new Window{Title="GPT Manager   /   Три концепта   ·   Тестовые данные",Width=980,Height=680,MinWidth=740,MinHeight=515,Background=B("#101010"),WindowStartupLocation=WindowStartupLocation.CenterScreen};
            Theme(win);win.PreviewKeyDown+=(o,e)=>{if(System.Windows.Input.Keyboard.Modifiers==(System.Windows.Input.ModifierKeys.Control|System.Windows.Input.ModifierKeys.Alt)&&e.Key==System.Windows.Input.Key.G){selected=1-selected;Render();e.Handled=true;}};Render();app.Run(win);
        }
    }
}
public class ConceptEntry {
    [STAThread] public static void Main(string[] args){Manager.Concepts.Main(args);}
}

