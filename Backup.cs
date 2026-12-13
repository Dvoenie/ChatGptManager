using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Xml.Serialization;
using System.Xml;
using System.Security.Cryptography;
using System.Web.Script.Serialization;

public partial class Manager {
    public class CopyData {
        public List<Account> Cards;
        public ProjectList Work;
        public List<CopyEntry> Files=new List<CopyEntry>();
        public bool Notes,Stats;
    }
    public class CopyEntry {public string Name,Text;}
    static readonly string[] portable={"preferences.txt","appearance.txt","language.txt","tray","silent","manual-only","keep-windows","hardware-rendering","close-on-auto","privacy"};
    static XmlSerializer CopySerializer(){
        var ignore=new XmlAttributeOverrides();
        foreach(var name in new[]{"DesktopPid","ProcessTicks","Opened"})
            ignore.Add(typeof(Account),name,new XmlAttributes{XmlIgnore=true});
        return new XmlSerializer(typeof(CopyData),ignore);
    }
    static readonly Lazy<XmlSerializer> copyXml=new Lazy<XmlSerializer>(CopySerializer);
    static string CopyFolder {get{return Path.Combine(root,"Backups");}}
    static string Fingerprint(string s){
        using(var sha=SHA256.Create())return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(s)));
    }
    static string Pack(CopyData data){
        using(var writer=new StringWriter()){
            copyXml.Value.Serialize(writer,data);
            var body=writer.ToString();
            return "GPT1 "+Fingerprint(body)+"\n"+body;
        }
    }
    static bool ValidKey(string key){Guid id;return Guid.TryParseExact(key,"N",out id);}
    static bool ExtraFile(string name,bool notes,bool stats){
        return (notes&&System.Text.RegularExpressions.Regex.IsMatch(name,@"\AProjects/[a-f0-9]{32}(?:/[0-9-]+)?\.md\z"))||
          (stats&&System.Text.RegularExpressions.Regex.IsMatch(name,@"\AUsage/[a-f0-9]{32}/[0-9]+\.csv\z"));
    }
    static CopyData UnpackCopy(string raw){
        int n=raw.IndexOf('\n');
        if(n!=49||raw.Length>32000000||raw.Substring(0,n)!="GPT1 "+Fingerprint(raw.Substring(n+1)))throw new InvalidDataException();
        CopyData b;
        using(var reader=XmlReader.Create(new StringReader(raw.Substring(n+1)),new XmlReaderSettings{
            DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=32000000}))
            b=(CopyData)copyXml.Value.Deserialize(reader);
        var ids=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var keys=new HashSet<int>();
        foreach(var a in b.Cards){
            if(!ValidKey(a.Id)||!ids.Add(a.Id)||String.IsNullOrWhiteSpace(a.Name)||a.Priority<0||a.Priority>9||
                a.LeaveAt<0||a.EnterAt>100||a.LeaveAt>=a.EnterAt||a.Shortcut<0||a.Shortcut>10||
                (a.Shortcut>0&&!keys.Add(a.Shortcut))||a.Limits.Any(q=>q==null||q.Left< -1||q.Left>100||q.Label==null))throw new InvalidDataException();
            a.DesktopPid=0;a.ProcessTicks=0;
        }
        foreach(var p in b.Work.Items)
            if(!ValidKey(p.Id)||!System.Text.RegularExpressions.Regex.IsMatch(p.Folder,@"^[A-Za-z]:\\")||
                Path.GetFullPath(p.Folder)!=p.Folder||p.Id!=ProjectId(p.Folder))throw new InvalidDataException();
        if(b.Work.Selected!=""&&!b.Work.Items.Any(p=>p.Id==b.Work.Selected))throw new InvalidDataException();
        var paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var f in b.Files){
            if(f.Text==null||!paths.Add(f.Name)||(!portable.Contains(f.Name)&&!ExtraFile(f.Name,b.Notes,b.Stats)))throw new InvalidDataException();
        }
        return b;
    }
    CopyData BackupSnapshot(bool notes,bool stats){
        if(projectError)throw new IOException(Lang.Get("Сначала восстановите список проектов."));
        var b=new CopyData{Cards=accounts,Work=projects,Notes=notes,Stats=stats};
        foreach(var name in portable){
            var path=Path.Combine(root,name);
            if(File.Exists(path))b.Files.Add(new CopyEntry{Name=name,Text=File.ReadAllText(path)});
        }
        foreach(var folder in new[]{notes?"Projects":null,stats?"Usage":null}){
            if(folder==null)continue;
            var dir=Path.Combine(root,folder);
            if(!Directory.Exists(dir))continue;
            RejectLink(dir);
            foreach(var sub in new[]{dir}.Concat(Directory.GetDirectories(dir).Where(x=>ValidKey(Path.GetFileName(x))))){
                RejectLink(sub);
                foreach(var path in Directory.GetFiles(sub)){
                    var name=path.Substring(root.Length+1).Replace('\\','/');
                    if(!ExtraFile(name,notes,stats))continue;
                    RejectLink(path);
                    b.Files.Add(new CopyEntry{Name=name,Text=File.ReadAllText(path)});
                }
            }
        }
        return b;
    }
    static void RejectLink(string path){
        if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new IOException();
    }
    static void SaveCopy(string path,CopyData data){
        string text=Pack(data);
        UnpackCopy(text);
        WriteLocal(path,text);
    }
    void BackupBeforeUpgrade(){
        var target=Path.Combine(CopyFolder,"before-3.5.0.gptbackup");
        if(File.Exists(target)||projectError||(!File.Exists(file)&&!File.Exists(ProjectFile)&&!portable.Any(x=>File.Exists(Path.Combine(root,x)))))return;
        SaveCopy(target,BackupSnapshot(false,false));
    }
    void SafetyCopy(){
        var name=DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fffffff")+".gptbackup";
        SaveCopy(Path.Combine(CopyFolder,name),BackupSnapshot(true,true));
    }
    static void CommitFiles(Dictionary<string,string> changes){
        var before=new Dictionary<string,byte[]>();
        try{
            foreach(var entry in changes){
                string path=entry.Key;
                for(var dir=Path.GetDirectoryName(path);dir!=null&&dir.Length>=root.Length;dir=Path.GetDirectoryName(dir))
                    if(Directory.Exists(dir))RejectLink(dir);
                if(File.Exists(path))RejectLink(path);
                before[path]=File.Exists(path)?File.ReadAllBytes(path):null;
                if(entry.Value==null){if(before[path]!=null)File.Delete(path);}
                else WriteLocal(path,entry.Value);
            }
        }catch{
            foreach(var pair in before.Reverse()){
                if(pair.Value!=null)File.WriteAllBytes(pair.Key,pair.Value);
                else if(File.Exists(pair.Key))File.Delete(pair.Key);
            }
            throw;
        }
    }
    void RestoreCopy(CopyData data){
        var changes=portable.ToDictionary(n=>Path.Combine(root,n),n=>(string)null);
        foreach(var f in data.Files)changes[Path.Combine(root,f.Name.Replace('/','\\'))]=f.Text;
        foreach(var a in data.Cards){
            if(!Directory.Exists(Path.Combine(Profile(a),"codex"))){
                a.Desktop=false;a.Limits.RemoveAll(q=>q.Automatic);
            }
        }
        changes[ProjectFile]=new JavaScriptSerializer().Serialize(data.Work);
        using(var stream=new MemoryStream()){
            xml.Serialize(stream,data.Cards);
            changes[file]=Encoding.UTF8.GetString(stream.ToArray()).TrimStart('\uFEFF');
        }
        SafetyCopy();
        CommitFiles(changes);
        launchGeneration++;CancelPending();
        accounts=data.Cards;projects=data.Work;failedProfile=null;
        SelectWindow(null);bands.Clear();expanded=null;balanceFilter=0;searchText="";
        Interval=60;strategy=Smart;LoadPreferences();LoadAppearance();LoadLanguage();
        monitor.Interval=TimeSpan.FromSeconds(Interval);
        RebindKeys();notice.Text=Lang.Get("Восстановлено. Проверьте вход в профили.");
    }
    void BackupPanel(){
        var notes=Setting(Lang.Get("Заметки и история"),Lang.Get("Могут содержать личные данные."),false,delegate{});
        var stats=Setting(Lang.Get("Расход лимитов"),Lang.Get("Локальная история замеров."),false,delegate{});
        var export=Btn(Lang.Get("Экспорт"),()=>{
            var dlg=new Microsoft.Win32.SaveFileDialog{FileName="GPT-"+DateTime.Now.ToString("yyyyMMdd"),DefaultExt=".gptbackup",Filter="GPT Manager|*.gptbackup"};
            editing=true;
            try{
                if(dlg.ShowDialog(this)!=true)return;
                SaveCopy(dlg.FileName,BackupSnapshot(notes.IsChecked==true,stats.IsChecked==true));
                notice.Text=Lang.Get("Копия сохранена");
            }finally{editing=false;}
        });
        var import=Btn(Lang.Get("Восстановить"),ImportCopy);
        rows.Children.Add(Gap(T(Lang.Get("Резервные копии"),17,ink,true),0,18,0,8));
        rows.Children.Add(SettingsPanel(Gap(Hint(Lang.Get("Карточки, проекты и настройки без авторизации. Копия не зашифрована. Автозапуск и права администратора задаются на каждом ПК отдельно.")),0,12),notes,Rule(),stats,Rule(),Gap(Row(Hint("Data / Backups"),export,import),0,10,0,10)));
    }
    void ImportCopy(){
        if(launching||checking||polling){notice.Text=Lang.Get("Дождитесь окончания проверки и повторите.");return;}
        var dlg=new Microsoft.Win32.OpenFileDialog{Filter="GPT Manager|*.gptbackup"};
        editing=true;
        try{
            if(dlg.ShowDialog(this)!=true)return;
            CopyData b;
            try{
                if(new FileInfo(dlg.FileName).Length>100000000)throw new InvalidDataException();
                b=UnpackCopy(File.ReadAllText(dlg.FileName));
            }catch{MessageBox.Show(this,Lang.Get("Неверная или повреждённая копия. Данные не изменены."));return;}
            var missing=b.Work.Items.Where(p=>!Directory.Exists(p.Folder)).ToList();
            var conflicts=b.Cards.Count(a=>accounts.Any(x=>x.Id==a.Id||String.Equals(a.Name,x.Name,StringComparison.OrdinalIgnoreCase)));
            var msg=Lang.Get("Текущие списки и настройки будут заменены. Перед восстановлением создаётся копия в Data/Backups.")+
                "\n\n"+Lang.Get("Профили")+" · "+accounts.Count+" → "+b.Cards.Count+
                "\n"+Lang.Get("Совпадения по имени или ID")+" · "+conflicts+
                "\n"+Lang.Get("Проекты")+" · "+projects.Items.Count+" → "+b.Work.Items.Count+
                "\n"+Lang.Get("Заметки и история")+" · "+b.Files.Count(x=>x.Name.StartsWith("Projects/"))+
                "\n"+Lang.Get("Файлы статистики")+" · "+b.Files.Count(x=>x.Name.StartsWith("Usage/"))+
                "\n"+Lang.Get("Файлы с совпадающими путями будут заменены")+" · "+b.Files.Count(x=>x.Name.Contains("/")&&File.Exists(Path.Combine(root,x.Name)))+
                "\n"+Lang.Get("Недоступные папки")+" · "+missing.Count+
                (Private?"":"\n"+String.Join("\n",missing.Take(6).Select(x=>x.Folder)))+
                "\n\n"+Lang.Get("На другом ПК войдите в аккаунты заново. Продолжить?");
            if(MessageBox.Show(this,msg,"GPT Manager",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)==MessageBoxResult.Yes)RestoreCopy(b);
        }finally{editing=false;Draw();}
    }
}
