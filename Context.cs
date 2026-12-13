using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

public partial class Manager {
    static string HistoryDir(Project p){return Path.ChangeExtension(NoteFile(p),null);}
    static string[] Revisions(Project p){
        var dir=HistoryDir(p);
        return Directory.Exists(dir)?Directory.GetFiles(dir,"*.md").OrderByDescending(x=>x).ToArray():new string[0];
    }
    static void SaveRevision(Project p,string text){
        var old=Note(p);
        if(old==text)return;
        if(File.Exists(NoteFile(p))){
            var dir=HistoryDir(p);
            Directory.CreateDirectory(dir);
            long ticks=DateTime.UtcNow.Ticks;
            while(File.Exists(Path.Combine(dir,ticks+".md")))ticks++;
            WriteLocal(Path.Combine(dir,ticks+".md"),old);
        }
        WriteLocal(NoteFile(p),text);
    }
    static string[] SplitContext(string text){
        var parts=new string[5];
        var chunks=text.Split(new[]{"<!-- GPT-Manager:"},StringSplitOptions.None);
        parts[0]=chunks[0].TrimEnd();
        for(int i=1;i<chunks.Length;i++){
            int n;
            var chunk=chunks[i];
            var end=chunk.IndexOf(" -->",StringComparison.Ordinal);
            int start=chunk.IndexOf('\n');
            if(end<0||start<0||!int.TryParse(chunk.Substring(0,end),out n)||n<1||n>4||parts[n]!=null)
                return new[]{text,"","","",""};
            parts[n]=chunk.Substring(start+1).TrimEnd();
        }
        return parts;
    }
    static string[] ContextLabels(){
        return new[]{Lang.Get("Свободная заметка"),Lang.Get("Что сделано"),Lang.Get("Где остановились"),Lang.Get("Следующий шаг"),Lang.Get("Что проверить")};
    }
    static string JoinContext(string[] fields){
        var titles=ContextLabels();
        string text=fields[0].TrimEnd();
        for(int i=1;i<fields.Length;i++)
            if(!String.IsNullOrWhiteSpace(fields[i]))text+="\n\n<!-- GPT-Manager:"+i+" --> ## "+titles[i]+"\n"+fields[i].TrimEnd();
        return text.TrimEnd();
    }
    static string GitSummary(string folder){
        var si=new ProcessStartInfo("git.exe","--no-optional-locks -c core.fsmonitor=false status --porcelain=v2 --branch -z --untracked-files=all --ignore-submodules=all"){
            UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=folder,RedirectStandardInput=true,
            RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8
        };
        // Resolve Git outside the selected workspace.
        var git=(Environment.GetEnvironmentVariable("PATH")??"").Split(';')
            .Where(s=>s.Length>2&&s[1]==':'&&s[2]=='\\').Select(s=>Path.Combine(s,"git.exe")).FirstOrDefault(File.Exists);
        if(git==null)return null;
        si.FileName=git;
        using(var proc=Process.Start(si)){
            proc.StandardInput.Close();proc.BeginErrorReadLine();
            var output=proc.StandardOutput.ReadToEndAsync();
            if(!proc.WaitForExit(5000)){proc.Kill();return null;}
            if(proc.ExitCode!=0||!output.Wait(1000))return null;
            var records=output.Result.Split('\0');
            string branch="",hash="";
            int changes=0;
            for(int i=0;i<records.Length;i++){
                string r=records[i];
                if(r.StartsWith("# branch.head "))branch=r.Substring(14);
                else if(r.StartsWith("# branch.oid "))hash=r.Substring(13);
                else if(r.Length>1&&"12u?".Contains(r[0])){changes++;if(r[0]=='2')i++;}
            }
            if(branch=="")return null;
            return "Git · "+branch+" · "+hash.Substring(0,Math.Min(8,hash.Length))+" · "+Lang.Get("Изменено файлов")+" "+changes;
        }
    }
    void EditNote(Project p){
        if(launching)return;
        if(Private){notice.Text=Lang.Get("Сначала отключите скрытие данных.");return;}
        var d=new Dialog(this,Lang.Get("Контекст · ")+ProjectName(p)){Width=660};
        var labels=ContextLabels();
        var original=Note(p);
        var parts=SplitContext(original);
        var fields=new TextBox[5];
        for(int i=0;i<5;i++){
            var box=d.Field(labels[i],parts[i]??"");
            box.MaxLength=64000;box.Height=i==0?100:67;box.AcceptsReturn=true;box.TextWrapping=TextWrapping.Wrap;
            box.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;fields[i]=box;
        }
        Func<string> draft=()=>JoinContext(fields.Select(x=>x.Text).ToArray());
        var history=Revisions(p);
        var choices=new ComboBox{Height=30,MinWidth=185,ItemsSource=history.Select(x=>{
            long stamp;
            return long.TryParse(Path.GetFileNameWithoutExtension(x),out stamp)&&stamp>=0&&stamp<=DateTime.MaxValue.Ticks?
                new DateTime(stamp,DateTimeKind.Utc).ToLocalTime().ToString("dd.MM.yyyy HH:mm:ss"):Path.GetFileName(x);
        }).ToArray()};
        if(history.Length>0)choices.SelectedIndex=0;
        var compare=Btn(Lang.Get("Сравнить"),()=>{
            string prior=File.ReadAllText(history[choices.SelectedIndex]);
            var preview=new Dialog(this,Lang.Get("Сравнить")){Width=730};
            var columns=new System.Windows.Controls.Primitives.UniformGrid{Columns=2};
            foreach(var pair in new[]{new[]{Lang.Get("Прошлая версия"),prior},new[]{Lang.Get("Сейчас"),draft()}})
                columns.Children.Add(Gap(Stack(T(pair[0],14,gold,true),Gap(new TextBox{Text=pair[1],IsReadOnly=true,TextWrapping=TextWrapping.Wrap,
                    VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Background=B(panel),Foreground=B(ink),Height=330,Padding=new Thickness(10)},0,8)),5,12,5));
            preview.Owner=d;preview.body.Children.Add(columns);
            preview.body.Children.Add(Gap(Btn(Lang.Get("Вернуть в редактор"),()=>{
                var previous=SplitContext(prior);
                for(int i=0;i<5;i++)fields[i].Text=previous[i]??"";
                preview.Close();
            }),0,16));
            preview.ShowDialog();
        });
        compare.IsEnabled=history.Length>0;
        var git=Btn(Lang.Get("Сводка Git"),delegate{});
        git.Click+=async delegate{
            git.IsEnabled=false;
            string summary=null;
            try{summary=await Task.Run(()=>GitSummary(p.Folder));}catch(Exception){}
            git.IsEnabled=true;
            if(!d.IsVisible)return;
            if(summary==null){MessageBox.Show(d,Lang.Get("Нет данных Git. Заметку можно сохранить вручную."));return;}
            if(MessageBox.Show(d,summary+"\n\n"+Lang.Get("Добавить в заметку?"),"Git",MessageBoxButton.YesNo)==MessageBoxResult.Yes)
                fields[0].AppendText("\n"+summary);
        };
        d.body.Children.Add(Gap(Row(choices,compare,git),0,16));
        var previewText=Btn(Lang.Get("Предпросмотр"),()=>{
            var preview=new Dialog(this,Lang.Get("Предпросмотр")){Owner=d,Width=630};
            var note=preview.Field(Lang.Get("Контекст"),draft());
            note.IsReadOnly=true;note.Height=360;note.TextWrapping=TextWrapping.Wrap;
            note.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
            preview.body.Children.Add(Gap(Btn(Lang.Get("Закрыть"),()=>preview.Close()),0,12));
            preview.ShowDialog();
        });
        var save=Btn(Lang.Get("Сохранить"),()=>{SaveRevision(p,draft());d.Close();},true);
        bool discard=false;
        var cancel=Btn(Lang.Get("Отмена"),()=>{discard=true;d.Close();});cancel.IsCancel=true;
        d.body.Children.Add(Gap(Hint(Lang.Get("Закрытие сохраняет черновик. «Отмена» отбрасывает правки. История остаётся на этом ПК.")),0,12));
        d.body.Children.Add(Gap(Row(previewText,cancel,save),0,14));
        var initial=draft();
        d.Closing+=(s,e)=>{
            if(discard||initial==draft())return;
            try{SaveRevision(p,draft());}
            catch(Exception){e.Cancel=true;MessageBox.Show(d,Lang.Get("Проверьте доступ на запись в папку менеджера."));}
        };
        editing=true;try{d.ShowDialog();}finally{editing=false;Draw();}
    }
}
