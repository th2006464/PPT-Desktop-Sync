using System;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PPTDesktopSync
{
    internal sealed class SettingsForm:Form
    {
        private readonly AppConfig initial;
        private readonly Func<AppConfig,string?> passwordFor;
        private readonly Func<AppConfig,string?,string?> save;
        private readonly Action clear;
        private readonly TextBox source=new TextBox(), username=new TextBox(), password=new TextBox(), target=new TextBox();
        private readonly RadioButton windows=new RadioButton {Text="当前 Windows 身份",AutoSize=true},
            explicitUser=new RadioButton {Text="指定 SMB 账号",AutoSize=true};
        private readonly CheckBox reveal=new CheckBox {Text="显示",AutoSize=true}, useDesktop=new CheckBox {Text="当前用户桌面",AutoSize=true},
            recursive=new CheckBox {Text="包含子文件夹",AutoSize=true},
            overwrite=new CheckBox {Text="更新已同步文件（保留本地修改）",AutoSize=true},
            autoStart=new CheckBox {Text="登录后自动启动",AutoSize=true},
            remember=new CheckBox {Text="安全保存 SMB 凭据",AutoSize=true};
        private readonly NumericUpDown interval=new NumericUpDown{Minimum=10,Maximum=86400,Width=100};
        private readonly Button test=new Button{Text="测试连接",AutoSize=true}, browse=new Button{Text="浏览...",AutoSize=true},
            saveButton=new Button{Text="保存并开始",AutoSize=true}, cancel=new Button{Text="取消",AutoSize=true},
            clearButton=new Button{Text="清除保存的凭据",AutoSize=true};
        private readonly Label message=new Label{AutoSize=true,MaximumSize=new Size(510,0),ForeColor=Color.DimGray};
        private bool cleared;
        public SettingsForm(AppConfig config,Func<AppConfig,string?> passwordFor,Func<AppConfig,string?,string?> save,Action clear)
        {
            initial=config; this.passwordFor=passwordFor; this.save=save;this.clear=clear;
            Text="PPT Desktop Sync · 设置"; StartPosition=FormStartPosition.CenterScreen; MinimizeBox=false; MaximizeBox=false;
            FormBorderStyle=FormBorderStyle.FixedDialog; Font=new Font("Microsoft YaHei UI",9F); AutoScaleMode=AutoScaleMode.Dpi;
            ClientSize=new Size(660,490);
            var main=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(20),ColumnCount=2,RowCount=13,AutoScroll=true};
            main.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,115));main.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            for(int n=0;n<13;n++)main.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(main);
            var title=new Label{Text="SMB → 桌面",Font=new Font(Font.FontFamily,16F,FontStyle.Bold),AutoSize=true,Margin=new Padding(2,0,2,12)};
            main.Controls.Add(title,0,0); main.SetColumnSpan(title,2);
            void Row(int r,string text,Control control)
            {
                main.Controls.Add(new Label{Text=text,AutoSize=true,Anchor=AnchorStyles.Left,Margin=new Padding(2,7,2,6)},0,r);
                control.Margin=new Padding(2,4,2,4); main.Controls.Add(control,1,r); control.Dock=DockStyle.Fill;
            }
            source.Text=config.SourcePath??""; source.MaxLength=1024; Row(1,"SMB 共享路径",source);
            FlowLayoutPanel group(params Control[] controls)
            {
                var f=new FlowLayoutPanel{FlowDirection=FlowDirection.LeftToRight,AutoSize=true,WrapContents=false,Dock=DockStyle.Fill}; f.Controls.AddRange(controls);return f;
            }
            windows.Checked=!config.Explicit; explicitUser.Checked=config.Explicit;
            Row(2,"认证方式",group(windows,explicitUser));
            username.Text=config.Username??""; username.MaxLength=256; Row(3,"用户名",username);
            password.UseSystemPasswordChar=true; password.MaxLength=1024;
            var passRow=new TableLayoutPanel{AutoSize=true,ColumnCount=2,Dock=DockStyle.Fill};passRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));passRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            password.Dock=DockStyle.Fill;passRow.Controls.Add(password,0,0);passRow.Controls.Add(reveal,1,0);Row(4,"密码",passRow);
            reveal.CheckedChanged+=(_,__)=>password.UseSystemPasswordChar=!reveal.Checked;
            remember.Checked=config.SaveCredential;
            Row(5,"凭据",group(remember,clearButton,test));
            useDesktop.Checked=config.TargetMode!="custom";
            Row(6,"目标模式",group(useDesktop));
            var targetRow=new TableLayoutPanel{AutoSize=true,ColumnCount=2,Dock=DockStyle.Fill};targetRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));targetRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            target.Text=useDesktop.Checked?AppConfig.Desktop:config.TargetPath; target.ReadOnly=useDesktop.Checked;target.Dock=DockStyle.Fill; targetRow.Controls.Add(target,0,0);targetRow.Controls.Add(browse,1,0);
            Row(7,"目标路径",targetRow);
            useDesktop.CheckedChanged+=(_,__)=>{target.ReadOnly=useDesktop.Checked;browse.Enabled=!useDesktop.Checked;if(useDesktop.Checked)target.Text=AppConfig.Desktop;};
            browse.Enabled=!useDesktop.Checked;
            browse.Click+=(_,__)=>{using(var f=new FolderBrowserDialog{Description="选择同步目标目录",SelectedPath=target.Text,ShowNewFolderButton=true})if(f.ShowDialog(this)==DialogResult.OK)target.Text=f.SelectedPath;};
            interval.Value=Math.Max(10,Math.Min(86400,config.ScanIntervalSeconds==0?60:config.ScanIntervalSeconds));
            Row(8,"扫描间隔（秒）",group(interval));
            recursive.Checked=config.IncludeSubfolders;overwrite.Checked=config.OverwriteUpdatedFiles;autoStart.Checked=config.AutoStartOnLogin;
            var switches=new FlowLayoutPanel{FlowDirection=FlowDirection.TopDown,AutoSize=true,WrapContents=false};
            switches.Controls.AddRange(new Control[]{recursive,overwrite,autoStart});
            Row(9,"同步策略",switches);
            Row(10,"状态",message);
            var hint=new Label{Text="只读取共享文件；不删除桌面文件。密码留空仅沿用同路径、同账号已保存凭据。",AutoSize=true,MaximumSize=new Size(600,0),ForeColor=Color.DimGray};
            main.Controls.Add(hint,0,11);main.SetColumnSpan(hint,2);
            var buttons=new FlowLayoutPanel{FlowDirection=FlowDirection.RightToLeft,AutoSize=true,Dock=DockStyle.Fill};
            buttons.Controls.AddRange(new Control[]{cancel,saveButton});main.Controls.Add(buttons,0,12);main.SetColumnSpan(buttons,2);
            AcceptButton=saveButton;CancelButton=cancel;cancel.DialogResult=DialogResult.Cancel;
            void Auth(){username.Enabled=password.Enabled=reveal.Enabled=remember.Enabled=explicitUser.Checked;}
            explicitUser.CheckedChanged+=(_,__)=>Auth();Auth();
            clearButton.Enabled=config.Explicit;
            clearButton.Click+=(_,__)=>{
                if(MessageBox.Show(this,"清除本程序已保存的 SMB 凭据并暂停同步？","清除凭据",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;
                try { this.clear();cleared=true;password.Clear();remember.Checked=false;message.Text="已清除。请输入新密码。"; }
                catch(Exception ex){message.Text=SmbAccess.Describe(ex);}
            };
            test.Click+=async (_,__)=>{
                AppConfig draft;string? secret;
                try{draft=Read();secret=Resolve(draft);}catch(ArgumentException e){message.Text=e.Message;return;}catch(Exception e){message.Text=SmbAccess.Describe(e);return;}
                test.Enabled=saveButton.Enabled=false;message.Text="正在测试 SMB 连接…";
                try{var result=await Task.Run(()=>SmbAccess.Test(draft,secret));if(!IsDisposed)message.Text=result;}
                catch(Exception ex){if(!IsDisposed)message.Text=SmbAccess.Describe(ex);}
                finally{if(!IsDisposed){test.Enabled=true;saveButton.Enabled=true;}}
            };
            saveButton.Click+=(_,__)=>{
                try{
                    var draft=Read();var secret=Resolve(draft);
                    var warning=this.save(draft,secret);
                    password.Clear();
                    if(warning!=null)MessageBox.Show(this,warning,"已保存",MessageBoxButtons.OK,MessageBoxIcon.Information);
                    DialogResult=DialogResult.OK;Close();
                }catch(ArgumentException e){message.Text=e.Message;}
                 catch(Exception ex){message.Text=SmbAccess.Describe(ex);}
            };
            FormClosed+=(_,__)=>password.Clear();
        }
        private AppConfig Read()
        {
            var draft=new AppConfig{
                SourcePath=source.Text.Trim(),AuthMode=explicitUser.Checked?"explicit":"windows",Username=username.Text.Trim(),
                SaveCredential=remember.Checked,TargetMode=useDesktop.Checked?"desktop":"custom",TargetPath=target.Text.Trim(),
                ScanIntervalSeconds=(int)interval.Value,IncludeSubfolders=recursive.Checked,OverwriteUpdatedFiles=overwrite.Checked,AutoStartOnLogin=autoStart.Checked};
            draft.Validate();
            return draft;
        }
        private string? Resolve(AppConfig draft)
        {
            if(!draft.Explicit) return null;
            if(password.Text.Length>0) return password.Text;
            if(!cleared && initial.Explicit && draft.CredentialTarget==initial.CredentialTarget)
            { var secret=passwordFor(draft); if(!string.IsNullOrEmpty(secret))return secret; }
            throw new ArgumentException("请输入 SMB 密码。");
        }
    }
}
