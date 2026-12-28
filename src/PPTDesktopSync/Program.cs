using System;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;

namespace PPTDesktopSync
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            string name=@"Local\PPTDesktopSync-"+(WindowsIdentity.GetCurrent().User?.Value??Environment.UserName);
            using(var mutex=new Mutex(true,name,out bool first))
            {
                if(!first)
                {
                    for(int i=0;i<10;i++)try { using(var signal=EventWaitHandle.OpenExisting(name+"-show"))signal.Set();break; }
                    catch(WaitHandleCannotBeOpenedException){Thread.Sleep(100);}
                    return;
                }
                using(var signal=new EventWaitHandle(false,EventResetMode.AutoReset,name+"-show"))
                {
                    Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
                    try { using(var context=new TrayContext(signal))Application.Run(context); }
                    catch(Exception ex)
                    {
                        AppFiles.Log("程序启动失败："+SmbAccess.Describe(ex));
                        MessageBox.Show(SmbAccess.Describe(ex),"PPT Desktop Sync",MessageBoxButtons.OK,MessageBoxIcon.Error);
                    }
                }
                mutex.ReleaseMutex();
            }
        }
    }
}
