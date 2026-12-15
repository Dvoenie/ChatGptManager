using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;

public partial class Manager {
    void TestSearchKeys(){
        accounts=Enumerable.Range(1,30).Select(i=>new Account{Name="demo-"+i}).ToList();
        ShowInTaskbar=false;ShowActivated=false;Show();
        Account picked=null;
        Exception failure=null;
        Dispatcher.BeginInvoke(new Action(()=>{
            var dialog=OwnedWindows.OfType<Dialog>().Single();
            try{
                var field=dialog.body.Children.OfType<System.Windows.Controls.TextBox>().Single();
                var source=System.Windows.PresentationSource.FromVisual(field);
                Action<System.Windows.Input.Key> press=k=>field.RaiseEvent(new System.Windows.Input.KeyEventArgs(
                    System.Windows.Input.Keyboard.PrimaryDevice,source,Environment.TickCount,k){
                        RoutedEvent=System.Windows.Input.Keyboard.PreviewKeyDownEvent
                    });
                for(int i=1;i<30;i++)press(System.Windows.Input.Key.Down);
                press(System.Windows.Input.Key.Enter);
            }catch(Exception e){failure=e;dialog.Close();}
        }),System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        FindAndSelect(a=>picked=a);
        if(failure!=null)throw failure;
        Check(picked==accounts.Last());
    }
    static void TestFeatures(){
        string oldRoot=root,oldFile=file;
        try{
            root=Path.Combine(root,"feature-test");file=Path.Combine(root,"accounts.xml");
            var app=new Manager();
            for(int i=1;i<=30;i++){
                var a=new Account{Name="demo-"+i,Group=i<=5?"team":"other",Priority=i==3?8:0,Desktop=true,
                    Login="Вход выполнен",DesktopPid=81234,ProcessTicks=12345678,Masked="private@invalid",Email=i+"private@invalid"};
                a.Limits.Add(new Quota{Label="Codex · 5 ч",Automatic=true,Left=i==1?0:50,Updated=DateTime.Now});
                app.accounts.Add(a);
            }
            var first=app.accounts[0];var second=app.accounts[1];var third=app.accounts[2];
            first.Shortcut=1;
            app.active=first.Id;
            Check(app.OrderedCards(app.accounts,"TEAM").Count()==5);
            Check(app.OrderedCards(app.accounts,"demo-30").Single()==app.accounts.Last());
            Check(app.Recent().Count==30&&app.Candidate(app.Recent())==third);
            third.EnterAt=60;
            Check(app.WhySkip(third,app.Recent())!=""&&app.Candidate(app.Recent())!=third);
            third.EnterAt=1;
            third.Limits[0].Updated=DateTime.Now.AddHours(-2);
            Check(!app.Recent().Contains(third.Id));
            third.Limits[0].Updated=DateTime.Now;
            var order=app.accounts.ToArray();
            app.MoveCard(order.Last(),first);
            Check(app.accounts.SequenceEqual(order)&&app.Candidate(app.Recent())==third);
            var saved=new Manager();
            Check(saved.OrderedCards(saved.accounts,"").First().Id==order.Last().Id);
            second.Pinned=true;
            Check(app.OrderedCards(app.accounts,"").First()==second);
            bool collision=false;
            try{app.ValidateKey(second,1);}catch{collision=true;}
            Check(collision);
            app.TogglePrivacy();
            Check(!app.GroupLabel(first).Contains("team")&&!app.CardName(first).Contains("demo"));
            app.TogglePrivacy();
            var source=new DesktopWindow{Pid=7,Started=100};
            app.observed=source;app.pending=third;
            int token=app.pendingToken;
            Check(app.PendingValid(token,app.launchGeneration,source,first.Id));
            app.PauseFor(15);
            Check(!app.AutoReady&&app.pending==null&&!app.PendingValid(token,app.launchGeneration,source,first.Id));
            app.pausedUntil=DateTime.UtcNow.AddSeconds(-1);
            Check(app.AutoReady);
            var folder=Directory.CreateDirectory(Path.Combine(root,"demo folder")).FullName;
            app.AddFolder(folder);var p=app.SelectedProject;
            string[] fields={"старый текст","one","two","three","four"};
            SaveRevision(p,fields[0]);SaveRevision(p,JoinContext(fields));
            Check(SplitContext(Note(p)).SequenceEqual(fields));
            SaveRevision(p,File.ReadAllText(Revisions(p).Single()));
            Check(Note(p)==fields[0]&&Revisions(p).Length==2);
            app.RecordUsage(first);
            app.SavePreference(120,Smart);
            app.BackupBeforeUpgrade();
            Check(UnpackCopy(File.ReadAllText(Path.Combine(CopyFolder,"before-3.5.0.gptbackup"))).Cards.Count==30);
            var simple=Pack(app.BackupSnapshot(false,false));
            Check(!simple.Contains("DesktopPid")&&!simple.Contains("ProcessTicks")&&!simple.Contains("private@invalid")&&!simple.Contains(fields[0]));
            var full=Pack(app.BackupSnapshot(true,true));
            var copy=UnpackCopy(full);
            Check(copy.Cards.Count==30&&copy.Cards[0].DesktopPid==0&&copy.Files.Any(f=>f.Name.StartsWith("Usage/"))&&copy.Files.Any(f=>f.Text==fields[0]));
            try{UnpackCopy(full+"x");Check(false);}catch(InvalidDataException){}
            var bad=UnpackCopy(full);
            bad.Files.Add(new CopyEntry{Name="../escape",Text="x"});
            try{UnpackCopy(Pack(bad));Check(false);}catch(InvalidDataException){}
            string marker=Path.Combine(root,"marker");
            File.WriteAllText(marker,"old");
            try{CommitFiles(new Dictionary<string,string>{{marker,"new"},{folder,"x"}});Check(false);}catch(IOException){}
            Check(File.ReadAllText(marker)=="old");
            root=Path.Combine(oldRoot,"restored");file=Path.Combine(root,"accounts.xml");
            var imported=new Manager();
            imported.RestoreCopy(copy);
            var reopened=new Manager();
            Check(reopened.accounts.Count==30&&reopened.Interval==120&&!reopened.accounts[0].Desktop);
            Check(reopened.accounts[0].Shortcut==1&&reopened.accounts[1].Pinned&&Note(reopened.SelectedProject)==fields[0]);
            Check(Revisions(reopened.SelectedProject).Length==2&&Directory.GetFiles(CopyFolder,"*.gptbackup").Length==1);
        }finally{root=oldRoot;file=oldFile;}
    }
}
