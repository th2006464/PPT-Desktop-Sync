using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace PPTDesktopSync
{
    internal static class CredentialVault
    {
        [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
        private struct Credential
        {
            public uint Flags,Type;
            [MarshalAs(UnmanagedType.LPWStr)] public string TargetName,Comment;
            public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
            public uint CredentialBlobSize;
            public IntPtr CredentialBlob;
            public uint Persist,AttributeCount;
            public IntPtr Attributes;
            [MarshalAs(UnmanagedType.LPWStr)] public string TargetAlias,UserName;
        }
        [DllImport("advapi32.dll",EntryPoint="CredWriteW",CharSet=CharSet.Unicode,SetLastError=true)]
        private static extern bool CredWrite(ref Credential value,uint flags);
        [DllImport("advapi32.dll",EntryPoint="CredReadW",CharSet=CharSet.Unicode,SetLastError=true)]
        private static extern bool CredRead(string target,uint type,uint flags,out IntPtr value);
        [DllImport("advapi32.dll",EntryPoint="CredDeleteW",CharSet=CharSet.Unicode,SetLastError=true)]
        private static extern bool CredDelete(string target,uint type,uint flags);
        [DllImport("advapi32.dll")] private static extern void CredFree(IntPtr ptr);
        private const uint Generic=1;
        public static string? Read(AppConfig config)
        {
            if (!config.Explicit||!config.SaveCredential) return null;
            if (!CredRead(config.CredentialTarget,Generic,0,out var ptr))
            {
                int code=Marshal.GetLastWin32Error(); if(code==1168) return null; throw new Win32Exception(code);
            }
            try
            {
                var item=(Credential)Marshal.PtrToStructure(ptr,typeof(Credential))!;
                if(!string.Equals(item.UserName,config.Username,StringComparison.OrdinalIgnoreCase)||item.CredentialBlobSize>2048||item.CredentialBlobSize%2!=0) return null;
                return Marshal.PtrToStringUni(item.CredentialBlob,(int)item.CredentialBlobSize/2);
            }
            finally { CredFree(ptr); }
        }
        public static void Write(AppConfig config,string password)
        {
            if(password.Length==0||password.Length>1024) throw new ArgumentException("密码不能为空或超过长度限制。");
            var ptr=Marshal.StringToCoTaskMemUni(password);
            try
            {
                var item=new Credential{Type=Generic,TargetName=config.CredentialTarget,UserName=config.Username,
                    CredentialBlob=ptr,CredentialBlobSize=(uint)(password.Length*2),Persist=2,Comment="PPT Desktop Sync"};
                if(!CredWrite(ref item,0)) throw new Win32Exception(Marshal.GetLastWin32Error());
            }
            finally { for(int i=0;i<(password.Length+1)*2;i++) Marshal.WriteByte(ptr,i,0); Marshal.FreeCoTaskMem(ptr); }
        }
        public static void Delete(AppConfig config)
        {
            if(!config.Explicit) return;
            if(!CredDelete(config.CredentialTarget,Generic,0))
            { int code=Marshal.GetLastWin32Error(); if(code!=1168) throw new Win32Exception(code); }
        }
    }
    internal static class SmbAccess
    {
        [DllImport("advapi32.dll",EntryPoint="LogonUserW",CharSet=CharSet.Unicode,SetLastError=true)]
        private static extern bool LogonUser(string user,string? domain,string password,int type,int provider,out SafeAccessTokenHandle token);
        // NEW_CREDENTIALS creates an isolated outbound identity: no drive mapping,
        // command line password or cancellation of another application's SMB session.
        public static T With<T>(AppConfig config,string? password,Func<T> work)
        {
            if(!config.Explicit) return work();
            if(string.IsNullOrEmpty(password)) throw new MissingCredentialException();
            string user=config.Username; string? domain=null;
            int slash=user.IndexOf('\\');
            if(slash>=0){domain=user.Substring(0,slash);user=user.Substring(slash+1);}
            else if(user.IndexOf('@')<0) domain=config.SourcePath.Substring(2).Split('\\')[0];
            if(!LogonUser(user,domain,password!,9,3,out var token)) throw new Win32Exception(Marshal.GetLastWin32Error());
            using(token) return WindowsIdentity.RunImpersonated(token,work);
        }
        public static string Test(AppConfig config,string? password)
        {
            return With(config,password,()=>{
                foreach(var path in Directory.EnumerateFileSystemEntries(config.SourcePath))
                {
                    var attr=File.GetAttributes(path);
                    if((attr&(FileAttributes.Directory|FileAttributes.ReparsePoint))!=0) continue;
                    if(Path.GetFileName(path).StartsWith("~$",StringComparison.Ordinal)) continue;
                    var ext=Path.GetExtension(path).ToLowerInvariant();
                    if(ext!=".ppt"&&ext!=".pptx"&&ext!=".pps"&&ext!=".ppsx") continue;
                    using(var stream=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite)) { stream.ReadByte(); }
                    return "连接成功；已验证目录及 PPT 读取权限。";
                }
                return "连接成功；可列出目录（当前没有可测试的 PPT）。";
            });
        }
        public static bool AuthFailure(Exception error)
        {
            if(error is MissingCredentialException) return true;
            var code=Code(error);
            return code==5||code==86||code==1219||code==1326||code==1330||code==1909||code==1327||code==1385||code==1244;
        }
        private static int Code(Exception ex) => ex is Win32Exception w?w.NativeErrorCode:ex.HResult&0xffff;
        public static string Describe(Exception ex)
        {
            if(ex is MissingCredentialException) return "需要 SMB 凭据，请打开设置。";
            if(ex is ArgumentException) return "配置或路径无效，请检查设置。";
            switch(Code(ex))
            {
                case 5: return "访问被拒绝，请检查共享权限和账号。";
                case 86: case 1326: return "SMB 用户名或密码错误，请重新输入。";
                case 1219:return "SMB 会话凭据冲突；请检查既有连接（程序不会断开其他连接）。";
                case 53: case 64: case 67: case 1231:return "无法连接 SMB，请检查网络和共享路径。";
                case 2: case 3:return "共享目录或文件不存在。";
                case 112:return "本地磁盘空间不足。";
                case 32: case 33:return "文件正在被占用，稍后重试。";
                case 1909:return "账户已锁定，请联系管理员。";
                default:return "操作失败（"+ex.GetType().Name+"，错误 "+Code(ex)+"）。";
            }
        }
    }
    internal sealed class MissingCredentialException:Exception { }
}
