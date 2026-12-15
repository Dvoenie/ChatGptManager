using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

public partial class Manager {
    DateTime pausedUntil;
    bool Paused {get{return DateTime.UtcNow<pausedUntil;}}
    int pendingToken;
    Account pending;
    int secondsLeft;
    TextBlock countdown;
    void CancelPending(){pendingToken++;pending=null;countdown=null;}
    void PauseFor(int minutes){
        CancelPending();pausedUntil=DateTime.UtcNow.AddMinutes(minutes);Draw();
        if(minutes==0)Poll();
    }
    string WhySkip(Account a,HashSet<string> fresh){
        if(a.Id==active)return Lang.Get("Текущий профиль");
        if(SameLogin(a,accounts.FirstOrDefault(x=>x.Id==active)))return Lang.Get("Одинаковый вход в нескольких профилях");
        if(a.SkipAuto)return Lang.Get("Только вручную");
        if(a.MissedChecks>0)return Lang.Get("Окно не отвечает");
        if(!fresh.Contains(a.Id)||!a.Limits.Any(q=>q.Automatic))return Lang.Get("Нет свежих данных");
        if(a.Limits.Any(q=>q.Value<0))return Lang.Get("Нужна проверка");
        if(a.Remaining<=0)return Lang.Get("Лимит исчерпан");
        if(a.Limits.Any(q=>q.Automatic&&(q.Value<a.EnterAt||q.Value<=a.LeaveAt)))
            return Lang.Get("Порог входа")+" "+a.EnterAt+"%";
        return "";
    }
    bool Due(Account current,HashSet<string> fresh){
        return current!=null&&current.MissedChecks==0&&fresh.Contains(current.Id)&&
            current.Limits.Any(q=>q.Automatic&&q.Value>=0&&q.Value<=current.LeaveAt);
    }
    Account Best(IEnumerable<Account> list,HashSet<string> fresh){
        return Choose(list.Where(a=>WhySkip(a,fresh)==""));
    }
    HashSet<string> Recent(){
        return new HashSet<string>(accounts.Where(a=>a.Login=="Вход выполнен"&&a.Limits.Where(q=>q.Automatic)
            .All(q=>q.Updated<=DateTime.Now&&q.Updated>=DateTime.Now.AddSeconds(-Interval-20))).Select(a=>a.Id));
    }
    string NextLabel(){
        if(external!=null)return Lang.Get("Вне менеджера");
        if(active=="")return Lang.Get("Нет активного окна");
        var best=Best(accounts,Recent());
        return best==null?Lang.Get("Нет кандидатов"):Lang.Get("Далее")+" · "+CardName(best);
    }
    void ShowRules(){
        var d=new Dialog(this,Lang.Get("Правила перехода")){Width=620};
        d.body.Children.Add(Gap(Hint(Lang.Get(strategies[strategy])+" · "+Lang.Get("Меняйте проценты для проверки. Реальные лимиты не изменятся.")),0,10));
        var result=Hint("");d.body.Children.Add(Gap(result,0,14));
        var simulate=new List<Account>();
        var reasons=new List<TextBlock>();
        var fresh=Recent();
        Action refresh=()=>{
            var best=Best(simulate,fresh);
            var current=simulate.FirstOrDefault(x=>x.Id==active);
            string state=external!=null?Lang.Get("Вне менеджера"):current==null?Lang.Get("Нет активного окна"):
                !fresh.Contains(current.Id)?Lang.Get("Нет свежих данных"):
                Due(current,fresh)?Lang.Get("Порог достигнут"):Lang.Get("Порог не достигнут");
            result.Text=state+" · "+(best==null?Lang.Get("Нет кандидатов"):Lang.Get("Далее")+" · "+CardName(best));
            for(int i=0;i<simulate.Count;i++){
                var a=simulate[i];
                string reason=WhySkip(a,fresh);
                if(reason=="")reason=(a==best?Lang.Get(strategies[strategy]):Lang.Get("Ниже в очереди"))+
                    (strategy==Smart?" · "+Lang.Get("приоритет")+" "+a.Priority:"")+" · "+a.Remaining+"%";
                reasons[i].Text=reason;
            }
        };
        foreach(var a in accounts){
            var sample=new Account{Id=a.Id,Name=a.Name,Email=a.Email,DetectedPlan=a.DetectedPlan,Priority=a.Priority,SkipAuto=a.SkipAuto,LeaveAt=a.LeaveAt,
                EnterAt=a.EnterAt,Opened=a.Opened,MissedChecks=a.MissedChecks,Limits=a.Limits.ToList()};
            simulate.Add(sample);
            var reason=Hint("");reasons.Add(reason);
            var input=new TextBox{Width=66,MaxLength=3,Background=B(panel),Foreground=B(ink),CaretBrush=B(ink),Padding=new Thickness(9,6,9,6),
                Text=a.Remaining==-1?"":Math.Max(0,a.Remaining).ToString(),ToolTip=Lang.Get("Тестовый остаток, %")};
            input.TextChanged+=delegate{
                int value;
                fresh.Remove(sample.Id);
                sample.Limits.RemoveAll(q=>q.Automatic);
                if(int.TryParse(input.Text,out value)&&value>=0&&value<=100){
                    sample.Limits.Add(new Quota{Automatic=true,Left=value});
                    fresh.Add(sample.Id);
                }
                refresh();
            };
            var title=CardName(a)+" · "+a.LeaveAt+"% → "+a.EnterAt+"%";
            d.body.Children.Add(Gap(Row(Stack(T(title,15,ink,true),reason),input),0,14));
        }
        refresh();
        d.body.Children.Add(Gap(Btn(Lang.Get("Закрыть"),()=>d.Close()),0,16));
        editing=true;try{d.ShowDialog();}finally{editing=false;}
    }
    string CountdownText(){
        return pending==null?"":CardName(pending)+" · "+(secondsLeft>0?secondsLeft+" "+Lang.Get("сек"):Lang.Get("Проверка…"));
    }
    readonly Border countdownHost=new Border();
    void CountdownBar(){
        countdownHost.Child=null;
        if(pending==null)return;
        countdown=T(CountdownText(),15,gold,true);
        countdownHost.Child=Gap(SettingsPanel(Row(countdown,Btn(Lang.Get("Отмена")+" · 15"+Lang.Get(" мин"),()=>PauseFor(15),false,soft,null,
            Lang.Get("Отменить и поставить на паузу на 15 минут")))),20,6,20,0);
    }
    bool PendingValid(int token,int generation,DesktopWindow source,string id){
        return token==pendingToken&&source!=null&&id==active&&external==null&&AutoReady&&!editing&&
            CanApply(generation,launchGeneration,launching,source,observed);
    }
    async Task Countdown(Account next,DesktopWindow source,int generation,string id,HashSet<string> fresh){
        var current=accounts.FirstOrDefault(x=>x.Id==id);
        if(current==null||pending!=null||source==null)return;
        int token=++pendingToken;
        pending=next;secondsLeft=10;
        try{
            Draw();
            if(tray!=null&&!IsActive&&!System.IO.File.Exists(silentFile))
                tray.ShowBalloonTip(5000,"GPT Manager",Lang.Get("Автопереход через 10 секунд")+" · "+CardName(next),System.Windows.Forms.ToolTipIcon.Info);
            while(secondsLeft>0){
                await Task.Delay(1000);
                if(!PendingValid(token,generation,source,id))return;
                secondsLeft--;
                if(countdown!=null)countdown.Text=CountdownText();
            }
            if(!accounts.Contains(current)||!accounts.Contains(next))return;
            var latest=await Task.WhenAll(new[]{current,next}.Select(a=>Task.Run(()=>ReadLimits(Profile(a)))));
            if(!PendingValid(token,generation,source,id))return;
            if(!accounts.Contains(current)||!accounts.Contains(next))return;
            bool ok=ApplyResult(current,latest[0]);
            ok=ApplyResult(next,latest[1])&&ok;
            if(ok){UpdateAlerts(current);RecordUsage(current);UpdateAlerts(next);RecordUsage(next);}
            Save();
            if(!ok){notice.Text=Lang.Get("Ошибка связи");return;}
            var foreground=GetForegroundWindow();
            var detected=await Task.Run(()=>DetectWindow(source));
            fresh.IntersectWith(Recent());
            if(!PendingValid(token,generation,source,id)||detected!=source||foreground!=GetForegroundWindow()||Candidate(fresh)!=next)return;
            CancelPending();Draw();Open(next,true);
        }catch(Exception){if(token==pendingToken)notice.Text=Lang.Get("Ошибка связи");}
        finally{if(token==pendingToken){CancelPending();Draw();}}
    }
}
