using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using System.Xml.Serialization;
using System.Text.RegularExpressions;
using System.Globalization;
using System.Windows.Markup;

public class Quota {
 public bool Automatic;
 public string Label="Основной";
 public int Left=-1;
 public DateTime Reset, Updated;
 public bool Expired {get{return Reset!=default(DateTime)&&Reset<=DateTime.Now;}}
 public int Value {get{return Expired?-1:Left;}}
 public string Time(){
  if(Reset==default(DateTime))return Lang.Get("Сброс не указан");
  if(Expired)return Lang.Get("Срок прошёл · проверьте остаток");
  var t=TimeSpan.FromMinutes(Math.Max(1,Math.Ceiling((Reset-DateTime.Now).TotalMinutes)));
  return Reset.ToString(Lang.Get("dd.MM в HH:mm"))+"   ·   "+(t.TotalDays>=1?t.Days+Lang.Get(" д "):"")+(t.TotalHours>=1?t.Hours+Lang.Get(" ч "):"")+(int)Math.Ceiling(t.TotalMinutes%60)+Lang.Get(" мин");
 }
 public static string Parse(string s,out string when){
  when="";
  var m=Regex.Match(s,@"(?<![\d.,])(\d{1,3})\s*%");
  if(!m.Success||Regex.Matches(s,"%").Count!=1||int.Parse(m.Groups[1].Value)>100)throw new Exception(Lang.Get("Вставьте один лимит с целым процентом, например «Осталось 35%»."));
  int p=int.Parse(m.Groups[1].Value);
  if(Regex.IsMatch(s,@"used|consumed|использовано|израсходовано|потрачено",RegexOptions.IgnoreCase))p=100-p;
  var r=Regex.Match(s,@"(?:через|\bin\b)\s*(?=\d)(?:(\d{1,3})\s*(?:h|ч)\w*\s*)?(?:(\d{1,2})\s*(?:m|м))?",RegexOptions.IgnoreCase);
  if(r.Groups[1].Success||r.Groups[2].Success)when=DateTime.Now.AddHours(int.Parse("0"+r.Groups[1].Value)).AddMinutes(int.Parse("0"+r.Groups[2].Value)).ToString("dd.MM.yyyy HH:mm");
  else {
   var v=Regex.Match(s,@"(?<!\d)(?:(\d{1,2}\.\d{1,2}(?:\.\d{4})?)[ ,]*(?:в )?)?([0-2]?\d:[0-5]\d)(\s*[ap]m)?",RegexOptions.IgnoreCase);
   if(v.Success && (v.Groups[1].Success||!Regex.IsMatch(s,@"завтра|tomorrow|utc|gmt|\b(?:jan|feb|mar|apr|may|jun|jul|aug|sep|oct|nov|dec|янв|фев|мар|апр|мая|июн|июл|авг|сен|окт|ноя|дек)",RegexOptions.IgnoreCase)))when=(v.Groups[1].Value+" "+v.Groups[2].Value+v.Groups[3].Value).Trim();
  }
  return p.ToString();
 }
 public static DateTime Read(string s){
  if(String.IsNullOrWhiteSpace(s))return default(DateTime);
  DateTime d;
  if(!DateTime.TryParseExact(s.Trim().ToUpperInvariant(),new[]{"H:mm","h:mm tt","d.M H:mm","d.M.yyyy H:mm","d.M h:mm tt","d.M.yyyy h:mm tt"},CultureInfo.InvariantCulture,DateTimeStyles.AllowWhiteSpaces,out d))throw new Exception(Lang.Get("Введите время 19:30 или дату и время 25.12.2026 19:30."));
  if(d<=DateTime.Now && !s.Contains("."))d=d.AddDays(1);
  if(d<=DateTime.Now)throw new Exception(Lang.Get("Укажите будущую дату сброса или очистите поле."));
  return d;
 }
}
public class Account {
 public string Id=Guid.NewGuid().ToString("N"),Name="",Plan="";
 public bool Desktop,KeepOpen,SkipAuto,Pinned;
 public string Group="";
 public int SortKey=int.MaxValue,Shortcut;
 public int Priority,LeaveAt,EnterAt=1;
 [XmlIgnore] public int MissedChecks;
 public bool Unresponsive {get{return MissedChecks>=2;}}
 [XmlIgnore] public string Login="Не проверен",DetectedPlan="",Masked="",Email="";
 public string Tariff {get{return String.IsNullOrEmpty(DetectedPlan)?Plan:DetectedPlan;}}
 public int DesktopPid;
 public long ProcessTicks;
 public DateTime Opened;
 public List<Quota> Limits=new List<Quota>();
 public int Remaining {get{return Limits.Count==0?-1:Limits.Min(q=>q.Value==0?-2:q.Value);}}
}
public partial class Manager:Window {
 static string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Data");
 static string file=Path.Combine(root,"accounts.xml");
 static XmlSerializer xml=new XmlSerializer(typeof(List<Account>));
 List<Account> accounts=new List<Account>();
 StackPanel rows=new StackPanel();
 bool hot,editing;
 string active="";
 void Save(){
  using(var f=File.Create(file+".tmp"))xml.Serialize(f,accounts);
  if(File.Exists(file))File.Replace(file+".tmp",file,file+".bak");else File.Move(file+".tmp",file);
 }
 [DllImport("user32.dll")]static extern bool RegisterHotKey(IntPtr h,int id,uint mods,uint key);
 [DllImport("user32.dll")]static extern bool SetForegroundWindow(IntPtr h);
 [DllImport("user32.dll")]static extern bool ShowWindowAsync(IntPtr h,int n);
 [DllImport("user32.dll")]static extern bool IsIconic(IntPtr h);
 Account Previous(){
  return accounts.Where(a=>a.Desktop&&a.Id!=active&&a.Opened!=default(DateTime)).OrderByDescending(a=>a.Opened).FirstOrDefault();
 }
 void Back(){
  var prev=Previous();
  if(prev!=null)Open(prev);else notice.Text=Lang.Get("Сначала откройте два разных профиля");
 }
 Account Next(string exclude=null){
  var current=accounts.FirstOrDefault(x=>x.Id==active);
  return Choose(accounts.Where(a=>!SameLogin(a,current)&&a.Id!=(exclude??active)&&!a.Unresponsive&&a.Login!="Нужен вход"&&a.Remaining!=-2));
 }
 void Switch(){
  var a=Next();if(a!=null)Open(a);else{WindowState=WindowState.Normal;Activate();MessageBox.Show(this,Lang.Get("Добавьте другой аккаунт или обновите остатки."),"GPT Manager");}
 }
 public Manager(){
  Directory.CreateDirectory(root);
  if(File.Exists(file))using(var f=File.OpenRead(file))accounts=(List<Account>)xml.Deserialize(f);
  LoadPreferences();LoadAppearance();LoadProjects();Layout();
  SourceInitialized+=delegate{
   if(Environment.GetCommandLineArgs().Contains("--test"))return;
   var src=HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
   hot=RegisterHotKey(src.Handle,1,0x4003,0x47);
   keyWindow=src.Handle;RebindKeys();
   PreviewKeyDown+=(s,e)=>{if(!editing&&e.Key==System.Windows.Input.Key.F&&System.Windows.Input.Keyboard.Modifiers==System.Windows.Input.ModifierKeys.Control){e.Handled=true;SearchProfiles();}};
   src.AddHook(Hook);StartTray();Draw();StartMonitor();
  };
  var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(15)};
  timer.Tick+=delegate{if(!editing)RefreshTimes();};timer.Start();
 }
 IntPtr Hook(IntPtr h,int msg,IntPtr w,IntPtr l,ref bool handled){
  if(msg==0x312&&!editing){handled=true;try{
    if(w.ToInt32()==1)Switch();
    else {var picked=accounts.FirstOrDefault(x=>x.Shortcut>0&&x.Shortcut+100==w.ToInt32());if(picked!=null)SelectProfile(picked);}
   }catch(Exception e){MessageBox.Show(e.Message);}}return IntPtr.Zero;
 }
 class Dialog:Window{
  public StackPanel body=new StackPanel();
  public Dialog(Manager owner,string title){
   Theme(this);Icon=owner.Icon;
   Resources["SelectionColor"]=owner.Resources["SelectionColor"];
   Title=title;Owner=owner;WindowStartupLocation=WindowStartupLocation.CenterOwner;Width=520;SizeToContent=SizeToContent.Height;MaxHeight=SystemParameters.WorkArea.Height;Background=B(bg);FontFamily=owner.FontFamily;
   body.Margin=new Thickness(28);body.Children.Add(T(title,23,ink,true));Content=new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
  }
  public TextBox Field(string label,string value){
   var t=T(label,14,muted);t.Margin=new Thickness(0,16,0,8);body.Children.Add(t);
   var f=new TextBox{Text=value,FontSize=16,Foreground=B(ink),CaretBrush=B(ivory),Background=B(panel),BorderBrush=B(line),Padding=new Thickness(12,9,12,9),MaxLength=100};
   f.Template=(ControlTemplate)XamlReader.Parse(@"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='TextBox'>
     <Border CornerRadius='8' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='1'>
       <ScrollViewer Name='PART_ContentHost'/>
     </Border>
     <ControlTemplate.Triggers><Trigger Property='IsKeyboardFocused' Value='True'><Setter Property='BorderBrush' Value='{DynamicResource SelectionColor}'/></Trigger></ControlTemplate.Triggers>
   </ControlTemplate>");
   if(body.Children.Count==2)Loaded+=delegate{f.Focus();};
   body.Children.Add(f);return f;
  }
  public void Run(Action save,Action delete,string ok){
   var del=Btn(Lang.Get("Убрать"),()=>{if(MessageBox.Show(this,Lang.Get("Убрать запись из списка? Локальные данные ChatGPT сохранятся."),Lang.Get("Подтверждение"),MessageBoxButton.YesNo)==MessageBoxResult.Yes){delete();Close();}},false,red);
   del.Visibility=delete==null?Visibility.Hidden:Visibility.Visible;del.HorizontalAlignment=HorizontalAlignment.Left;
   var cancel=Btn(Lang.Get("Отмена"),Close);cancel.IsCancel=true;
   var commit=Btn(ok,()=>{save();Close();},true);commit.IsDefault=true;
   var buttons=Row(del,cancel,commit);buttons.Margin=new Thickness(0,23,0,0);body.Children.Add(buttons);
   var app=(Manager)Owner;app.editing=true;try{ShowDialog();}finally{app.editing=false;app.Draw();}
  }
 }
 void Edit(Account a){
  if(Private){notice.Text=Lang.Get("Сначала отключите скрытие данных.");return;}
  Account created=null;
  var d=new Dialog(this,a==null?Lang.Get("Добавить аккаунт"):Lang.Get("Изменить аккаунт"));
  var name=d.Field(Lang.Get("Как назвать аккаунт?"),a==null?"":a.Name);
  var plan=d.Field(Lang.Get("Тариф или рабочее пространство"),a==null?"":a.Plan);
  var hint=T(a==null?Lang.Get("Войдите в ChatGPT для Windows в новом профиле."):Lang.Get("Имя и тариф изменятся только в GPT Manager."),13,muted);hint.Margin=new Thickness(0,15,0,0);d.body.Children.Add(hint);
  var keep=Setting(Lang.Get("Не закрывать окно"),Lang.Get("Оставлять открытым при любом переключении."),a!=null&&a.KeepOpen,delegate{});
  var skip=Setting(Lang.Get("Только вручную"),Lang.Get("Не переходить на этот профиль автоматически."),a!=null&&a.SkipAuto,delegate{});
  d.body.Children.Add(Gap(SettingsPanel(keep,Rule(),skip),0,16));
  var group=d.Field(Lang.Get("Группа"),a==null?"":a.Group);
  var key=d.Field(Lang.Get("Ctrl + Alt + цифра · пустое поле отключает"),a==null||a.Shortcut==0?"":(a.Shortcut%10).ToString());
  var pin=Setting(Lang.Get("Закрепить"),Lang.Get("Показывать в начале списка."),a!=null&&a.Pinned,delegate{});
  d.body.Children.Add(pin);
  var priority=d.Field(Lang.Get("Приоритет в «Умном выборе» · от 0 до 9, выше важнее"),(a==null?0:a.Priority).ToString());
  var leave=d.Field(Lang.Get("Автопереход с профиля при остатке, % · 0–99"),(a==null?0:a.LeaveAt).ToString());
  var enter=d.Field(Lang.Get("Минимум для автоперехода на профиль, % · 1–100"),(a==null?1:a.EnterAt).ToString());
  d.body.Children.Add(Gap(T(Lang.Get("Порог входа должен быть выше порога ухода."),13,muted),0,8));
  d.Run(()=>{
   int p,l,e;
   if(!int.TryParse(priority.Text,out p)||p<0||p>9)throw new Exception(Lang.Get("Укажите приоритет от 0 до 9."));
   if(!int.TryParse(leave.Text,out l)||!int.TryParse(enter.Text,out e)||l<0||e>100||l>=e)
    throw new Exception(Lang.Get("Укажите целые проценты от 0 до 100. Порог входа должен быть выше порога ухода."));
   var s=name.Text.Trim();if(s.Length==0||accounts.Any(x=>x!=a&&String.Equals(x.Name,s,StringComparison.OrdinalIgnoreCase)))throw new Exception(Lang.Get("Укажите уникальное имя профиля."));
   int digit=0;
   if(key.Text!=""){
    if(key.Text.Length!=1||!int.TryParse(key.Text,out digit))throw new Exception(Lang.Get("Введите одну цифру."));
    if(digit==0)digit=10;
   }
   ValidateKey(a,digit);
   var item=a??new Account();item.Group=group.Text.Trim();item.Pinned=pin.IsChecked==true;item.Shortcut=digit;item.Name=s;item.Plan=plan.Text.Trim()==""?"Тариф не указан":plan.Text.Trim();
   item.KeepOpen=keep.IsChecked==true;item.SkipAuto=skip.IsChecked==true;
   item.Priority=p;item.LeaveAt=l;item.EnterAt=e;
   if(a==null){accounts.Add(item);created=item;}Save();RebindKeys();

  },a==null?null:(Action)(()=>{accounts.Remove(a);RebindKeys();if(failedProfile==a)failedProfile=null;Save();ForgetUsage(a);}),a==null?Lang.Get("Создать и войти"):Lang.Get("Сохранить"));
  if(created!=null)Open(created);
 }
 void Limit(Account a,Quota q){
  if(Private){notice.Text=Lang.Get("Сначала отключите скрытие данных.");return;}
  var d=new Dialog(this,Lang.Get("Лимит · ")+a.Name);
  var label=d.Field(Lang.Get("Модель или период"),q==null?Lang.Get("Основной"):q.Label);
  var left=d.Field(Lang.Get("Осталось, %   ·   оставьте пустым, если неизвестно"),q==null||q.Value<0?"":q.Value.ToString());
  var reset=d.Field(Lang.Get("Местное время сброса   ·   19:30 или 25.12.2026 19:30"),q==null||q.Expired||q.Reset==default(DateTime)?"":q.Reset.ToString("dd.MM.yyyy HH:mm"));
  var quick=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(-8,12,0,8)};
  foreach(int hours in new[]{1,3,5,24})quick.Children.Add(Btn("+"+hours+Lang.Get(" ч"),()=>reset.Text=DateTime.Now.AddHours(hours).ToString("dd.MM.yyyy HH:mm")));
  quick.Children.Add(Btn(Lang.Get("Очистить"),()=>reset.Clear()));d.body.Children.Add(quick);
  var paste=Btn(Lang.Get("Вставить из буфера"),()=>{
   string time;left.Text=Quota.Parse(Clipboard.GetText(),out time);reset.Text=time;
   MessageBox.Show(d,Lang.Get("Проверьте остаток и время перед сохранением. Процент без подписи считается остатком.")+(time==""?Lang.Get(" Время не распознано. Введите его вручную."):""),Lang.Get("Импорт"));
  });paste.HorizontalAlignment=HorizontalAlignment.Left;paste.Margin=new Thickness(0,15,0,8);d.body.Children.Add(paste);
  var hint=T(Lang.Get("Скопируйте один лимит из настроек ChatGPT, например «Осталось 35%. Сброс через 2 ч 15 мин». Если сегодня это время уже прошло, сброс назначится на завтра."),13,muted);hint.TextWrapping=TextWrapping.Wrap;d.body.Children.Add(hint);
  d.Run(()=>{
   int n=-1;if(left.Text.Trim()!=""&&(!int.TryParse(left.Text.Trim().TrimEnd('%'),out n)||n<0||n>100))throw new Exception(Lang.Get("Остаток — целое число от 0 до 100."));
   var date=Quota.Read(reset.Text);var s=label.Text.Trim();
   if(s==""||a.Limits.Any(x=>x!=q&&String.Equals(x.Label,s,StringComparison.OrdinalIgnoreCase)))throw new Exception(Lang.Get("Введите уникальное название лимита."));
   var item=q??new Quota();item.Label=s;item.Left=n;item.Reset=date;item.Updated=DateTime.Now;if(q==null)a.Limits.Add(item);Save();
  },q==null?null:(Action)(()=>{a.Limits.Remove(q);Save();}),Lang.Get("Сохранить"));
 }
 static void Check(bool ok){if(!ok)throw new Exception("Test failed");}
 void Test(){
  TestUpdates();TestFeatures();
  TestPreferences();TestProjects();TestUsage();TestAppearance();TestLanguage();
  string t;Check(Quota.Parse("Использовано 32% сброс через 2 ч 15 мин",out t)=="68"&&Math.Abs((Quota.Read(t)-DateTime.Now).TotalMinutes-135)<1.1);
  Check(Quota.Parse("40% left resets 9:30 PM",out t)=="40"&&Quota.Read(t).Hour==21);
  Check(Quota.Parse("Осталось 5%. Сброс в 19:30",out t)=="5"&&Quota.Read(t).Hour==19);
  bool rejected=false;try{Quota.Parse("10% 22%",out t);}catch{rejected=true;}Check(rejected);
  var a=new Account{Name=Lang.Get("Личный"),Plan="Plus"};var b=new Account{Name=Lang.Get("Рабочий"),Plan="Business"};accounts.Add(a);accounts.Add(b);
  var q=new Quota{Left=70,Reset=DateTime.Now.AddHours(3)};a.Limits.Add(q);Check(Next()==a);q.Left=0;Check(Next()==b);active=b.Id;Check(Next()==null);Check(Next(a.Id)==b);q.Reset=DateTime.Now.AddMinutes(-1);Check(Next()==a&&q.Value==-1);
  Save();Save();Check(new Manager().accounts[0].Limits[0].Left==0);
  Draw();Measure(new Size(920,740));Arrange(new Rect(0,0,920,740));UpdateLayout();
 }
 static string AdminFile {get{return Path.Combine(root,"run-as-admin");}}
 static bool IsAdministrator(){
  using(var identity=System.Security.Principal.WindowsIdentity.GetCurrent())
   return new System.Security.Principal.WindowsPrincipal(identity).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
 }
 static bool RequestAdmin(string[] args,bool elevated){
  return args.Length==0&&!elevated&&File.Exists(AdminFile);
 }
 static bool StartAsAdmin(){
  try{
   using(var current=Process.GetCurrentProcess())
   using(var child=Process.Start(new ProcessStartInfo(current.MainModule.FileName){
    UseShellExecute=true,Verb="runas",WorkingDirectory=AppDomain.CurrentDomain.BaseDirectory
   }))return child!=null;
  }catch(System.ComponentModel.Win32Exception e){
   if(e.NativeErrorCode!=1223)MessageBox.Show(Lang.Get("Запуск от имени администратора не удался. Менеджер продолжит работу с обычными правами.\n")+e.Message,"GPT Manager");
   return false;
  }
 }
 [STAThread] public static int Main(string[] args){
  bool test=args.Contains("--test");
  if(args.Length==2&&args[0]=="--apply-update")return ApplyUpdate(args[1]);
  try{
   if(test){root=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString());file=Path.Combine(root,"test.xml");var app=new Manager();app.Test();app.TestDesktop().GetAwaiter().GetResult();if(args.Contains("--preview"))app.Preview();if(args.Contains("--windows"))TestWindows();return 0;}
   using(var mutex=new System.Threading.Mutex(false,"Local\\GptManagerDesktop")){
    if(!mutex.WaitOne(0)){foreach(var p in Process.GetProcessesByName(Process.GetCurrentProcess().ProcessName))if(p.MainWindowHandle!=IntPtr.Zero){ShowWindowAsync(p.MainWindowHandle,9);SetForegroundWindow(p.MainWindowHandle);}return 0;}
    if(RequestAdmin(args,IsAdministrator())){
     // Release the single-instance lock before starting the elevated copy.
     mutex.ReleaseMutex();
     if(StartAsAdmin()||!mutex.WaitOne(0))return 0;
    }
    LoadLanguage();
    var application=new Application();
    var manager=new Manager();
    manager.BackupBeforeUpgrade();
    manager.Loaded+=manager.StartUpdates;
    application.Run(manager);
   }
   return 0;
  }catch(Exception e){if(test)Console.Error.WriteLine(e);else MessageBox.Show(e.Message,"GPT Manager");return 1;}
 }
}
