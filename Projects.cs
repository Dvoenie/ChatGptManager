using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using Forms=System.Windows.Forms;

public partial class Manager {
    const string folderIcon="M2 6 Q2 4 4 4 H9 L12 7 H20 Q22 7 22 9 V18 Q22 20 20 20 H4 Q2 20 2 18 Z M2 10 H22";
    public class Project {
        public string Id,Folder;
    }
    public class ProjectList {
        public List<Project> Items=new List<Project>();
        public string Selected="";
    }
    ProjectList projects=new ProjectList();
    bool projectError;
    static string ProjectFile {get{return Path.Combine(root,"projects.json");}}
    Project SelectedProject {get{return projects.Items.FirstOrDefault(x=>x.Id==projects.Selected);}}
    static string NoteFile(Project p){
        return Path.Combine(root,"Projects",Guid.ParseExact(p.Id,"N").ToString("N")+".md");
    }
    static string ProjectName(Project p){return new DirectoryInfo(p.Folder).Name;}
    static string Note(Project p){
        return File.Exists(NoteFile(p))?File.ReadAllText(NoteFile(p)):"";
    }
    static void WriteLocal(string fileName,string value){
        Directory.CreateDirectory(Path.GetDirectoryName(fileName));
        var tmp=fileName+"."+Guid.NewGuid().ToString("N")+".tmp";
        File.WriteAllText(tmp,value,new UTF8Encoding(false));
        if(File.Exists(fileName))File.Replace(tmp,fileName,fileName+".bak");
        else File.Move(tmp,fileName);
    }
    void LoadProjects(){
        try{
            if(!File.Exists(ProjectFile))return;
            var list=new JavaScriptSerializer().Deserialize<ProjectList>(File.ReadAllText(ProjectFile));
            foreach(var p in list.Items){
                NoteFile(p);
                if(!Path.IsPathRooted(p.Folder)||Path.GetFullPath(p.Folder)!=p.Folder)throw new InvalidDataException();
            }
            projects=list;
        }catch(Exception){projectError=true;}
    }
    void StoreProjects(List<Project> items,string selected){
        if(projectError)throw new IOException(Lang.Get("Проверьте Data\\projects.json и его резервную копию."));
        var backup=Path.Combine(root,"accounts.before-projects.xml");
        if(!File.Exists(backup)&&File.Exists(file))File.Copy(file,backup);
        var list=new ProjectList{Items=items,Selected=selected};
        WriteLocal(ProjectFile,new JavaScriptSerializer().Serialize(list));
        projects=list;
    }
    static string ProjectId(string folder){
        // Re-adding a removed folder should recover its local note.
        using(var hash=System.Security.Cryptography.SHA256.Create()){
            var bytes=hash.ComputeHash(Encoding.UTF8.GetBytes(folder.TrimEnd('\\').ToUpperInvariant()));
            return new Guid(bytes.Take(16).ToArray()).ToString("N");
        }
    }
    void AddFolder(string path){
        if(!Directory.Exists(path)||path.StartsWith(@"\\")||!Path.IsPathRooted(path))
            throw new IOException(Lang.Get("Выберите доступную локальную папку."));
        var folder=new DirectoryInfo(path).FullName;
        var list=projects.Items.ToList();
        var p=list.FirstOrDefault(x=>String.Equals(x.Folder.TrimEnd('\\'),folder.TrimEnd('\\'),StringComparison.OrdinalIgnoreCase));
        if(p==null){p=new Project{Folder=folder,Id=ProjectId(folder)};list.Add(p);}
        StoreProjects(list,p.Id);
    }
    void PickProject(){
        using(var dialog=new Forms.FolderBrowserDialog{Description=Lang.Get("Выберите папку проекта для всех профилей"),ShowNewFolderButton=false}){
            editing=true;
            try{if(dialog.ShowDialog()!=Forms.DialogResult.OK)return;AddFolder(dialog.SelectedPath);}
            finally{editing=false;}
        }
        Draw();
    }
    void EditNote(Project p){
        var d=new Dialog(this,Lang.Get("Контекст · ")+ProjectName(p));
        d.body.Children.Add(Gap(Hint(Lang.Get("Запишите цель, что уже сделано и следующий шаг. Заметка общая для ваших аккаунтов. Не указывайте пароли и ключи.")),0,12));
        var box=d.Field(Lang.Get("Заметка для продолжения"),Note(p));
        box.MaxLength=16000;box.Height=200;box.AcceptsReturn=true;box.TextWrapping=TextWrapping.Wrap;
        box.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
        d.Run(()=>WriteLocal(NoteFile(p),box.Text.Trim()),null,Lang.Get("Сохранить"));
    }
    static string Draft(Project p,bool inline){
        string text=Lang.Get("Продолжим работу с проектом ")+p.Folder+Lang.Get(". Сверь текущее состояние файлов с инструкциями AGENTS.md, если они есть. Если это Git-репозиторий, проверь изменения через git status и git diff.");
        if(!File.Exists(NoteFile(p))||new FileInfo(NoteFile(p)).Length==0)return text+Lang.Get(" Уточни следующий шаг.");
        return text+(inline?Lang.Get("\n\nКонтекст работы:\n")+Note(p):Lang.Get(" Прочитай мою заметку о ходе работы из файла ")+NoteFile(p)+Lang.Get(". Если файл недоступен, попроси меня вставить заметку."));
    }
    static string ProjectLink(Project p){
        if(!Directory.Exists(p.Folder))throw new IOException(Lang.Get("Папка проекта недоступна. Выберите другую папку или отключите общий проект."));
        return "codex://threads/new?path="+Uri.EscapeDataString(p.Folder)+"&prompt="+Uri.EscapeDataString(Draft(p,false));
    }
    void CopyNote(Project p){
        Clipboard.SetText(Draft(p,true));
        notice.Text=Lang.Get("Контекст скопирован. Вставьте в новый чат.");
    }
    void ShowProjects(){page=1;section=4;scroll.ScrollToTop();Draw();}
    void ProjectBar(){
        var p=SelectedProject;
        if(p==null){
            var pick=Btn(Lang.Get("Общие проекты"),ShowProjects,false,soft,folderIcon,null,true);
            pick.HorizontalAlignment=HorizontalAlignment.Left;pick.Margin=new Thickness(0,8,0,0);
            rows.Children.Add(pick);return;
        }
        var choose=Btn(ProjectName(p),ShowProjects,false,gold,folderIcon,p.Folder,true);
        choose.HorizontalAlignment=HorizontalAlignment.Left;choose.MaxWidth=240;choose.Margin=new Thickness(0);
        var draft=Btn(Lang.Get("Контекст"),()=>EditNote(p),false,soft,pencil);
        var copy=Btn("",()=>CopyNote(p),false,soft,"M8 8 H20 V21 H8 Z M4 16 H3 V3 H15 V5",Lang.Get("Скопировать контекст"));
        var start=Btn(Lang.Get("Продолжить"),()=>{
            var a=accounts.FirstOrDefault(x=>x.Id==active);
            if(external!=null)Process.Start(new ProcessStartInfo(ProjectLink(p)){UseShellExecute=true});
            else if(a!=null)Open(a,false,true);
            else notice.Text=Lang.Get("Выберите аккаунт на карточке");
        },false,ink,arrow,Lang.Get("Новый чат в выбранной папке"));
        start.IsEnabled=external!=null||accounts.Any(x=>x.Id==active);
        var bar=Wrap(Row(choose,draft,copy,start),panel,10,new Thickness(6,5,10,5));
        rows.Children.Add(Gap(bar,0,12));
    }
    void ProjectSettings(){
        Heading(Lang.Get("Общие проекты"));
        if(projectError){rows.Children.Add(Hint(Lang.Get("Не удалось прочитать Data\\projects.json. Проверьте копию projects.json.bak.")));return;}
        rows.Children.Add(Hint(Lang.Get("При смене профиля менеджер попросит Codex открыть новый чат в выбранной папке. Проверьте аккаунт и черновик перед отправкой. История остаётся в исходном профиле.")));
        var add=Btn(Lang.Get("Добавить папку"),PickProject,true,null,plus);
        var off=Btn(Lang.Get("Отключить"),()=>{StoreProjects(projects.Items,"");Draw();});
        off.IsEnabled=SelectedProject!=null;
        rows.Children.Add(Gap(Row(T(SelectedProject==null?Lang.Get("Отключено"):Lang.Get("Выбрана одна папка"),13,muted),off,add),0,16,0,8));
        foreach(var p in projects.Items){
            bool current=p==SelectedProject;
            var choose=Btn(current?Lang.Get("Выбран"):Lang.Get("Выбрать"),()=>{StoreProjects(projects.Items,p.Id);Draw();},false,current?gold:soft,current?tick:null);
            choose.IsEnabled=!current;
            var edit=Btn("",()=>EditNote(p),false,soft,pencil,Lang.Get("Изменить заметку"));
            var remove=Btn("",()=>{
                if(MessageBox.Show(this,Lang.Get("Убрать папку из списка? Файлы проекта и заметка сохранятся."),Lang.Get("Общие проекты"),MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
                StoreProjects(projects.Items.Where(x=>x!=p).ToList(),current?"":projects.Selected);Draw();
            },false,muted,"M6 6 L18 18 M6 18 L18 6",Lang.Get("Убрать из списка"));
            var label=Stack(T(ProjectName(p),15,current?gold:ink,true),Gap(T(p.Folder,12,muted),0,4));label.ToolTip=p.Folder;
            rows.Children.Add(Gap(SettingsPanel(Gap(Row(label,choose,edit,remove),0,12,0,12)),0,8));
        }
        rows.Children.Add(Gap(Hint(Lang.Get("Заметки хранятся в Data\\Projects рядом с менеджером. Если Codex не открыл папку, откройте её вручную и вставьте контекст кнопкой копирования на вкладке «Аккаунты».")),0,16));
    }
    void TestProjects(){
        var app=new Manager();
        string dir=Directory.CreateDirectory(Path.Combine(root,"Работа & тест #1")).FullName;
        app.AddFolder(dir);app.AddFolder(dir+"\\");
        var p=app.SelectedProject;
        Check(app.projects.Items.Count==1&&new Manager().SelectedProject.Id==p.Id);
        WriteLocal(NoteFile(p),"первая");WriteLocal(NoteFile(p),"вторая");
        Check(File.ReadAllText(NoteFile(p)+".bak")=="первая"&&Draft(p,true).Contains("вторая"));
        string link=ProjectLink(p);
        Check(link.Contains(Uri.EscapeDataString(dir))&&!Uri.UnescapeDataString(link).Contains("вторая"));
        Check(!Directory.EnumerateFileSystemEntries(dir).Any());
        app.ShowProjects();app.StoreProjects(app.projects.Items,"");Check(new Manager().SelectedProject==null);
        var start=app.ProjectStart("ChatGPT.exe",Path.Combine(root,"isolated"),link);
        Check(start.Arguments.EndsWith("\""+link+"\"")&&start.EnvironmentVariables["CODEX_HOME"]==Path.Combine(root,"isolated","codex"));
        app.StoreProjects(new List<Project>(),"");
        app.AddFolder(dir);
        Check(Note(app.SelectedProject)=="вторая");
        app.StoreProjects(new List<Project>(),"");
    }
}
