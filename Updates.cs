using System;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Linq;
using System.Diagnostics;
using System.Security.Cryptography;

using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;

public partial class Manager {
    const string repo="Dvoenie/ChatGptManager";
    const string archive="GPT-Manager-Windows-x64.zip";
    const string suffix=".pending.exe";
    static string Executable {get{return Process.GetCurrentProcess().MainModule.FileName;}}
    readonly TextBlock updateBanner=new TextBlock {
        Visibility=Visibility.Collapsed,Background=B("#303331"),Foreground=B("#FFFFFF"),
        Padding=new Thickness(24,10,24,10),TextWrapping=TextWrapping.Wrap
    };
    bool checking;
    string updateStatus=Lang.Get("Автопроверка при запуске");

    void UpdateStatus(string status,string banner){
        updateStatus=status;
        updateBanner.Text=banner;
        updateBanner.Visibility=banner==null?Visibility.Collapsed:Visibility.Visible;
        if(page==1)Draw();
    }

    async void StartUpdates(object sender,RoutedEventArgs e){
        Loaded-=StartUpdates;
        var args=Environment.GetCommandLineArgs();
        if(args.Contains("--updated")){
            UpdateStatus(Lang.Get("Установлена версия ")+version,Lang.Get("GPT Manager обновлён до версии ")+version);
            for(int i=0;i<20&&File.Exists(Executable+suffix);i++){
                await Task.Delay(250);
                try{File.Delete(Executable+suffix);}catch(IOException){}catch(UnauthorizedAccessException){}
            }
            await Task.Delay(4500);
            if(!checking)updateBanner.Visibility=Visibility.Collapsed;
        }else if(args.Contains("--update-failed")){
            UpdateStatus(Lang.Get("Не удалось установить обновление"),Lang.Get("Сохранена прежняя версия. Повторите проверку в настройках."));
        }else CheckUpdates(false);
    }

    static Version NewVersion(string tag){
        if(tag==null||!Regex.IsMatch(tag,@"\Av[0-9]+\.[0-9]+\.[0-9]+\z"))throw new InvalidDataException();
        var next=Version.Parse(tag.Substring(1));
        return next>Version.Parse(version)?next:null;
    }

    static byte[] Unpack(byte[] zip,string checksum){
        using(var sha=SHA256.Create()){
            string hash=BitConverter.ToString(sha.ComputeHash(zip)).Replace("-","");
            if(!String.Equals(checksum.Trim(),hash+"  "+archive,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(Lang.Get("Контрольная сумма не совпадает."));
        }
        using(var package=new ZipArchive(new MemoryStream(zip),ZipArchiveMode.Read)){
            var entry=package.GetEntry("GptManager.exe");
            if(entry==null||entry.Length<1||entry.Length>32*1024*1024)throw new InvalidDataException();
            byte[] data=new byte[(int)entry.Length];
            using(var input=entry.Open()){
                int pos=0;
                while(pos<data.Length){
                    int count=input.Read(data,pos,data.Length-pos);
                    if(count==0)throw new InvalidDataException();
                    pos+=count;
                }
                if(input.ReadByte()!=-1)throw new InvalidDataException();
            }
            return data;
        }
    }

    async void CheckUpdates(bool manual){
        if(checking)return;
        checking=true;
        bool found=false;
        UpdateStatus(Lang.Get("Проверяем обновления…"),null);
        try{
            ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;
            using(var client=new HttpClient()){
                client.DefaultRequestHeaders.UserAgent.ParseAdd("GPT-Manager/"+version);
                client.Timeout=TimeSpan.FromSeconds(30);
                client.MaxResponseContentBufferSize=32*1024*1024;
                string json=await client.GetStringAsync("https://api.github.com/repos/"+repo+"/releases/latest");
                var release=new JavaScriptSerializer().Deserialize<System.Collections.Generic.Dictionary<string,object>>(json);
                Version next=NewVersion((string)release["tag_name"]);
                if(next==null){
                    UpdateStatus(Lang.Get("Установлена последняя версия"),null);
                    return;
                }
                found=true;
                if(!editing)ShowManager();
                UpdateStatus(Lang.Get("Загрузка версии ")+next,Lang.Get("Доступна версия ")+next+Lang.Get(". Загружаем обновление. GPT Manager перезапустится автоматически."));
                string url="https://github.com/"+repo+"/releases/download/v"+next+"/";
                string hash=await client.GetStringAsync(url+"SHA256.txt");
                byte[] zip=await client.GetByteArrayAsync(url+archive);
                string pending=Executable+suffix;
                await Task.Run(delegate{
                    var bytes=Unpack(zip,hash);
                    if(File.Exists(pending))File.Delete(pending);
                    using(var output=new FileStream(pending,FileMode.CreateNew,FileAccess.Write))
                        output.Write(bytes,0,bytes.Length);
                    if(System.Reflection.AssemblyName.GetAssemblyName(pending).Version.ToString(3)!=next.ToString())
                        throw new InvalidDataException();
                });
                UpdateStatus(Lang.Get("Готово к установке"),Lang.Get("Версия ")+next+Lang.Get(" загружена. После завершения текущего действия менеджер перезапустится."));
                await Task.Delay(3000);
                while(editing||launching||polling||!IsEnabled)await Task.Delay(500);
                Process.Start(pending,"--apply-update "+Process.GetCurrentProcess().Id);
                Close();
            }
        }catch(Exception ex){
            string error=found?Lang.Get("Обновление не установлено"):Lang.Get("Не удалось проверить обновления");
            UpdateStatus(error,found||manual?error+Lang.Get(". Повторите проверку в настройках."):null);
            updateBanner.ToolTip=ex.Message;
        }finally{
            checking=false;
            if(page==1)Draw();
        }
    }

    // Run from the verified pending executable so the original can be replaced after exit.
    static int ApplyUpdate(string id){
        string self=Executable;
        if(!self.EndsWith(".exe"+suffix,StringComparison.OrdinalIgnoreCase))return 1;
        string target=self.Substring(0,self.Length-suffix.Length);
        try{
            try{
                using(var parent=Process.GetProcessById(int.Parse(id))){
                    if(!parent.WaitForExit(30000))throw new TimeoutException();
                }
            }catch(ArgumentException){ /* Already exited. */ }
            ReplaceAndStart(self,target,delegate{
                using(var child=Process.Start(target,"--updated")){
                    if(child==null||(child.WaitForExit(3000)&&child.ExitCode!=0))
                        throw new IOException(Lang.Get("Ошибка запуска новой версии."));
                }
            });
        }catch(Exception error){
            try{Process.Start(target,"--update-failed");}
            catch(Exception){MessageBox.Show(error.Message,"GPT Manager");}
            return 1;
        }
        return 0;
    }

    static void ReplaceAndStart(string self,string target,Action start){
        string temp=target+"."+Guid.NewGuid().ToString("N");
        string backup=temp+".bak";
        try{
            File.Copy(self,temp);
            File.Replace(temp,target,backup);
            try{start();}
            catch{
                File.Replace(backup,target,null);
                throw;
            }
        }finally{
            try{File.Delete(temp);}catch(Exception){}
        }
        try{File.Delete(backup);}catch(Exception){}
    }

    static void TestUpdates(){
        Directory.CreateDirectory(root);
        string old=Path.Combine(root,"original"),next=Path.Combine(root,"new");
        File.WriteAllText(old,"old");
        File.WriteAllText(next,"new");
        try{
            ReplaceAndStart(next,old,delegate{throw new IOException();});
            Check(false);
        }catch(IOException){Check(File.ReadAllText(old)=="old");}
        ReplaceAndStart(next,old,delegate{Check(File.ReadAllText(old)=="new");});
        Check(File.ReadAllText(old)=="new");
        Check(NewVersion("v"+version)==null&&NewVersion("v0.0.0")==null);
        Check(NewVersion("v99999.0.0")!=null);
        try{NewVersion("v3.0.0/other");Check(false);}catch(InvalidDataException){}
        using(var stream=new MemoryStream()){
            using(var zip=new ZipArchive(stream,ZipArchiveMode.Create,true))
                using(var output=zip.CreateEntry("GptManager.exe").Open())output.WriteByte(42);
            byte[] bytes=stream.ToArray();
            using(var sha=SHA256.Create()){
                string hash=BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","")+"  "+archive;
                Check(Unpack(bytes,hash).Single()==42);
                bytes[0]^=1;
                try{Unpack(bytes,hash);Check(false);}catch(InvalidDataException){}
            }
        }
    }
}
