using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Runtime.InteropServices;

public partial class Manager {
    string searchText="";
    string PrivacyPath {get{return Path.Combine(root,"privacy");}}
    bool Private {get{return File.Exists(PrivacyPath);}}
    string CardName(Account a){
        if(!Private)return a.Name;
        int n=accounts.FindIndex(x=>x.Id==(a==external?active:a.Id));
        return n<0?"Codex":Lang.Get("Профиль")+" "+(n+1);
    }
    string GroupLabel(Account a){
        return (a.Pinned?"★ ":"")+CardName(a)+(Private||String.IsNullOrEmpty(a.Group)?"":" · "+a.Group);
    }
    IEnumerable<Account> OrderedCards(IEnumerable<Account> list,string query){
        return list.Where(a=>String.IsNullOrWhiteSpace(query)||GroupLabel(a).IndexOf(query.Trim(),StringComparison.CurrentCultureIgnoreCase)>=0)
            .OrderByDescending(a=>a.Pinned).ThenBy(a=>a.SortKey);
    }
    void TogglePrivacy(){
        Flip(PrivacyPath);searchText="";notice.Text="GPT Manager";notice.ToolTip=null;
        if(tray!=null)tray.Text="GPT Manager";
        CloseMini();Draw();
    }
    void MoveCard(Account source,Account target){
        if(source==target||!accounts.Contains(source)||!accounts.Contains(target))return;
        var list=OrderedCards(accounts,"").ToList();
        int slot=list.IndexOf(target);
        list.Remove(source);list.Insert(slot,source);source.Pinned=target.Pinned;
        for(int i=0;i<list.Count;i++)list[i].SortKey=i+1;
        Save();Draw();
    }
    void Draggable(FrameworkElement box,FrameworkElement grip,Account a){
        if(a==external)return;
        Point? start=null;
        grip.Cursor=Cursors.SizeAll;
        grip.PreviewMouseLeftButtonDown+=(s,e)=>{start=e.GetPosition(grip);};
        grip.PreviewMouseLeftButtonUp+=delegate{start=null;};
        grip.MouseMove+=(s,e)=>{
            if(start==null||e.LeftButton!=MouseButtonState.Pressed||(e.GetPosition(grip)-start.Value).Length<7)return;
            start=null;
            DragDrop.DoDragDrop(grip,new DataObject("GptManager.Profile",a.Id),DragDropEffects.Move);
        };
        box.AllowDrop=true;
        box.Drop+=(s,e)=>{
            var id=e.Data.GetData("GptManager.Profile") as string;
            var from=accounts.FirstOrDefault(x=>x.Id==id);
            if(from!=null)MoveCard(from,a);
        };
    }
    [DllImport("user32.dll")]static extern bool UnregisterHotKey(IntPtr hwnd,int id);
    IntPtr keyWindow;
    readonly HashSet<int> registered=new HashSet<int>();
    bool Bind(int key){
        return keyWindow==IntPtr.Zero||RegisterHotKey(keyWindow,100+key,0x4003,(uint)(0x30+key%10));
    }
    void RebindKeys(){
        if(keyWindow==IntPtr.Zero)return;
        foreach(var k in registered)UnregisterHotKey(keyWindow,100+k);
        registered.Clear();
        foreach(var a in accounts.Where(x=>x.Shortcut>0)){
            if(Bind(a.Shortcut))registered.Add(a.Shortcut);
            else notice.Text=Lang.Get("Сочетание занято")+" · Ctrl+Alt+"+(a.Shortcut%10);
        }
    }
    void ValidateKey(Account a,int key){
        if(key==0)return;
        if(accounts.Any(x=>x!=a&&x.Shortcut==key))throw new Exception(Lang.Get("Сочетание занято"));
        if(!registered.Contains(key)&&keyWindow!=IntPtr.Zero){
            if(!Bind(key))throw new Exception(Lang.Get("Сочетание занято"));
            UnregisterHotKey(keyWindow,100+key);
        }
    }
    void SearchProfiles(){FindAndSelect(SelectProfile);}
    void FindAndSelect(Action<Account> select){
        var d=new Dialog(this,Lang.Get("Найти профиль"));
        var field=d.Field(Lang.Get("Имя или группа · ↑ ↓ Enter"),searchText);
        var list=new ListBox{Height=240,Background=B(panel),Foreground=B(ink),FontSize=16,BorderThickness=new Thickness(0)};
        d.body.Children.Add(Gap(list,0,10));
        Account[] matches=null;
        Action fill=()=>{
            matches=OrderedCards(DisplayAccounts(),field.Text).ToArray();
            list.ItemsSource=matches.Select(GroupLabel).ToArray();
            list.SelectedIndex=matches.Length>0?0:-1;
        };
        field.TextChanged+=delegate{fill();};fill();
        Account chosen=null;
        Action pick=()=>{if(list.SelectedIndex>=0){chosen=matches[list.SelectedIndex];d.Close();}};
        field.PreviewKeyDown+=(s,e)=>{
            if(e.Key==Key.Enter){e.Handled=true;pick();return;}
            if(e.Key==Key.Down||e.Key==Key.Up){
                list.SelectedIndex=Math.Min(matches.Length-1,Math.Max(0,list.SelectedIndex+(e.Key==Key.Down?1:-1)));
                if(list.SelectedItem!=null)list.ScrollIntoView(list.SelectedItem);
                e.Handled=true;
            }
        };
        list.MouseDoubleClick+=delegate{pick();};
        var open=Btn(Lang.Get("Показать"),pick,true);open.IsDefault=true;
        d.body.Children.Add(Gap(Row(Hint("Ctrl + F"),Btn(Lang.Get("Фильтр"),()=>{searchText=field.Text;balanceFilter=0;d.Close();}),open),0,16));
        editing=true;try{d.ShowDialog();}finally{editing=false;Draw();}
        if(chosen!=null)select(chosen);
    }
    void QuickTools(){
        var search=Btn("",SearchProfiles,false,soft,"M16 16 L22 22 M18 10 A8 8 0 1 1 2 10 A8 8 0 1 1 18 10","Ctrl + F",true);
        var privacy=Btn("",TogglePrivacy,false,Private?gold:muted,"M2 12 Q12 -3 22 12 Q12 27 2 12 M4 3 L20 21",Lang.Get("Скрывать имена и почту"),true);
        var rules=Btn("",ShowRules,false,soft,bolt,Lang.Get("Правила перехода"),true);
        var label=T(NextLabel(),13,soft,true);
        var row=Row(label,rules,search,privacy);
        foreach(var m in new[]{15,30,60}){
            var b=Btn(m+Lang.Get(" мин"),()=>PauseFor(m),false,muted,null,Lang.Get("Приостановить переходы"),true);
            row.Children.Insert(0,b);DockPanel.SetDock(b,Dock.Right);
        }
        if(Paused){
            var resume=Btn("▶ "+pausedUntil.ToLocalTime().ToString("HH:mm"),()=>PauseFor(0),false,gold,null,Lang.Get("Возобновить"),true);
            row.Children.Insert(0,resume);DockPanel.SetDock(resume,Dock.Right);
        }
        rows.Children.Add(Gap(row,0,4));
        if(searchText!=""){
            var clear=Btn("×  "+searchText,()=>{searchText="";Draw();},false,gold);
            clear.HorizontalAlignment=HorizontalAlignment.Left;rows.Children.Add(clear);
        }
    }
}
