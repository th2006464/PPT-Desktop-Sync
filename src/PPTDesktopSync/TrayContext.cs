using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using PPTDesktopSync.Core;
using Timer=System.Windows.Forms.Timer;

namespace PPTDesktopSync
{
    internal sealed class TrayContext:ApplicationContext
    {
        private AppConfig config=new AppConfig();
        private string? sessionPassword;
        private readonly EventWaitHandle show;
        private readonly NotifyIcon tray=new NotifyIcon();
        private readonly ContextMenuStrip menu=new ContextMenuStrip();
        private readonly Timer timer=new Timer{Interval=400};
        private readonly ToolStripMenuItem stateItem=new ToolStripMenuItem {Enabled=false}, start=new ToolStripMenuItem("开始同步"),
            pause=new ToolStripMenuItem("暂停同步"), once=new ToolStripMenuItem("立即同步"), settings=new ToolStripMenuItem("设置…"),
            logs=new ToolStripMenuItem("查看日志"), exit=new ToolStripMenuItem("退出");
        private readonly Icon green=StatusIcon(Color.SeaGreen),blue=StatusIcon(Color.RoyalBlue),gray=StatusIcon(Color.Gray),red=StatusIcon(Color.Firebrick),yellow=StatusIcon(Color.DarkGoldenrod);
        private Task<SyncResult>? worker; private CancellationTokenSource? cancellation;
        private bool configured,paused=true,closing,showOnStart,openSettings;
        private int failures;
        private DateTime due=DateTime.UtcNow, lastSuccess=DateTime.MinValue;
        private string lastError="", status="需要配置";
        public TrayContext(EventWaitHandle show)
        {
            this.show=show;
            try{config=AppFiles.Load();config.Validate();configured=true;sessionPassword=CredentialVault.Read(config);paused=config.Explicit&&string.IsNullOrEmpty(sessionPassword);showOnStart=paused;}
            catch(Exception){configured=false;paused=true;showOnStart=true;}
            menu.Items.AddRange(new ToolStripItem[]{new ToolStripMenuItem("PPT Desktop Sync"){Enabled=false},stateItem,new ToolStripSeparator(),
                start,pause,once,new ToolStripSeparator(),settings,logs,new ToolStripSeparator(),exit});
            start.Click+=(_,__)=>Start();pause.Click+=(_,__)=>Pause();once.Click+=(_,__)=>RunOnce();
            settings.Click+=(_,__)=>ShowSettings();logs.Click+=(_,__)=>OpenLog();exit.Click+=(_,__)=>CloseApplication();
            tray.ContextMenuStrip=menu;tray.Icon=yellow;tray.Visible=true;
            tray.MouseClick+=(_,e)=>{if(e.Button==MouseButtons.Left)ShowSettings();};
            tray.DoubleClick+=(_,__)=>ShowSettings();
            timer.Tick+=(_,__)=>Tick();timer.Start();
            SetState(!configured?"需要配置":paused?"需要凭据":"正在监控",!configured||paused?yellow:green);
        }
        [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr handle);
        private static Icon StatusIcon(Color color)
        {
            using(var b=new Bitmap(32,32))
            using(var g=Graphics.FromImage(b))
            {
                g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;g.Clear(Color.Transparent);
                using(var brush=new SolidBrush(color))g.FillEllipse(brush,2,2,28,28);
                using(var pen=new Pen(Color.White,2.5f)){g.DrawLines(pen,new[]{new Point(9,16),new Point(14,21),new Point(23,11)});}
                IntPtr ptr=b.GetHicon();try{return (Icon)Icon.FromHandle(ptr).Clone();}finally{DestroyIcon(ptr);}
            }
        }
        private void SetState(string text,Icon icon)
        {
            status=text;stateItem.Text="状态："+text;var tooltip="PPT Sync · "+text+(lastSuccess==DateTime.MinValue?"":" · "+lastSuccess.ToLocalTime().ToString("MM-dd HH:mm"));
            tray.Text=tooltip.Length>63?tooltip.Substring(0,63):tooltip;tray.Icon=icon;
            start.Enabled=!closing&&configured&&paused;pause.Enabled=!closing&&configured&&!paused;
            once.Enabled=!closing&&configured&&worker==null;settings.Enabled=!closing;logs.Enabled=!closing;exit.Enabled=!closing;
        }
        private void Tick()
        {
            if(closing)
            {
                if(worker==null||worker.IsCompleted){FinishWorker();ExitThread();}
                return;
            }
            if(worker!=null&&worker.IsCompleted)FinishWorker();
            if(showOnStart){showOnStart=false;ShowSettings();return;}
            if(show.WaitOne(0)){ShowSettings();return;}
            if(configured&&!paused&&worker==null&&DateTime.UtcNow>=due)RunOnce();
        }
        private string? PasswordFor(AppConfig draft)
        {
            if(config.Explicit&&draft.CredentialTarget==config.CredentialTarget)
                return sessionPassword??CredentialVault.Read(config);
            return null;
        }
        private string? Save(AppConfig draft,string? secret)
        {
            draft.Validate();
            if(draft.Explicit&&string.IsNullOrEmpty(secret))throw new MissingCredentialException();
            var before=config;
            if(draft.Explicit&&draft.SaveCredential)CredentialVault.Write(draft,secret!);
            AppFiles.Save(draft);
            // Remove only the previous program-owned credential after the new config is durable.
            if(before.Explicit&&(!draft.Explicit||!draft.SaveCredential||before.CredentialTarget!=draft.CredentialTarget))
                try{CredentialVault.Delete(before);}catch(Exception e){AppFiles.Log("旧凭据清除失败："+SmbAccess.Describe(e));}
            if(draft.Explicit&&!draft.SaveCredential&&(!before.Explicit||before.CredentialTarget!=draft.CredentialTarget))
                try{CredentialVault.Delete(draft);}catch(Exception e){AppFiles.Log("旧凭据清除失败："+SmbAccess.Describe(e));}
            config=draft;configured=true;sessionPassword=secret;paused=false;failures=0;lastError="";due=DateTime.UtcNow;
            cancellation?.Cancel();
            SetState(worker!=null?"等待当前任务结束":"正在监控",green);
            try{AppFiles.AutoStart(draft.AutoStartOnLogin);}
            catch(Exception e){return "同步设置已保存，但开机启动配置失败："+SmbAccess.Describe(e);}
            if(worker==null)RunOnce();
            return null;
        }
        private void ClearCredential()
        {
            CredentialVault.Delete(config);sessionPassword=null;config.SaveCredential=false;AppFiles.Save(config);Pause();
        }
        private void ShowSettings()
        {
            if(closing||openSettings)return;
            openSettings=true;
            try{using(var form=new SettingsForm(config,PasswordFor,Save,ClearCredential))form.ShowDialog();}
            finally{openSettings=false;}
        }
        private void Start()
        {
            if(!configured){ShowSettings();return;}
            if(config.Explicit&&string.IsNullOrEmpty(sessionPassword)){ShowSettings();return;}
            paused=false;failures=0;due=DateTime.UtcNow;SetState("正在监控",green);
            if(worker==null)RunOnce();
        }
        private void Pause()
        {
            paused=true;cancellation?.Cancel();SetState(worker==null?"已暂停":"正在暂停",gray);
        }
        private void RunOnce()
        {
            if(closing||!configured||worker!=null)return;
            if(config.Explicit&&string.IsNullOrEmpty(sessionPassword)){paused=true;SetState("需要凭据",yellow);ShowSettings();return;}
            var snapshot=config.Options();var auth=config;var password=sessionPassword;
            cancellation=new CancellationTokenSource();var ct=cancellation.Token;
            worker=Task.Run(()=>SmbAccess.With(auth,password,()=>new SyncEngine(AppFiles.StatePath,AppFiles.Log).Run(snapshot,ct)),ct);
            SetState("正在扫描 / 复制",blue);
        }
        private void FinishWorker()
        {
            if(worker==null||!worker.IsCompleted)return;
            try
            {
                var result=worker.GetAwaiter().GetResult();
                failures=0;lastError="";if(result.Errors==0)lastSuccess=DateTime.UtcNow;due=DateTime.UtcNow.AddSeconds(config.ScanIntervalSeconds);
                if(result.Copied>0||result.Conflicts>0||result.Errors>0)AppFiles.Log($"扫描结果：同步 {result.Copied}，冲突 {result.Conflicts}，错误 {result.Errors}，跳过 {result.Skipped}。");
                SetState(paused?"已暂停":result.Errors>0?"部分文件未同步":result.Conflicts>0?"有本地冲突":"正在监控",paused?gray:result.Errors>0||result.Conflicts>0?yellow:green);
            }
            catch(OperationCanceledException){due=DateTime.UtcNow;SetState(paused?"已暂停":"正在监控",paused?gray:green);}
            catch(Exception e)
            {
                var message=SmbAccess.Describe(e);failures=Math.Min(failures+1,6);
                due=DateTime.UtcNow.AddSeconds(Math.Min(3600,Math.Max(60,config.ScanIntervalSeconds)*(1<<failures)));
                if(SmbAccess.AuthFailure(e))paused=true;
                AppFiles.Log(message);SetState(message,red);
                if(message!=lastError&&!closing){tray.BalloonTipTitle="PPT Desktop Sync";tray.BalloonTipText=message;tray.ShowBalloonTip(3000);}
                lastError=message;
            }
            finally{worker=null;cancellation?.Dispose();cancellation=null;SetState(status,tray.Icon??gray);}
        }
        private void OpenLog()
        {
            try{Directory.CreateDirectory(AppFiles.DirectoryPath);if(!File.Exists(AppFiles.LogPath))File.WriteAllText(AppFiles.LogPath,"");Process.Start(new ProcessStartInfo(AppFiles.LogPath){UseShellExecute=true});}
            catch(Exception e){MessageBox.Show(SmbAccess.Describe(e),"无法打开日志");}
        }
        private void CloseApplication()
        {
            if(closing)return;closing=true;paused=true;cancellation?.Cancel();SetState("正在安全退出",gray);
            if(worker==null)ExitThread();
        }
        protected override void ExitThreadCore()
        {
            timer.Stop();tray.Visible=false;tray.Dispose();menu.Dispose();timer.Dispose();
            green.Dispose();blue.Dispose();gray.Dispose();red.Dispose();yellow.Dispose();
            sessionPassword=null;base.ExitThreadCore();
        }
    }
}
