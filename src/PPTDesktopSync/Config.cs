using System;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;
using PPTDesktopSync.Core;

namespace PPTDesktopSync
{
    [DataContract]
    internal sealed class AppConfig
    {
        [DataMember(Name="schemaVersion")] public int SchemaVersion { get; set; } = 1;
        [DataMember(Name="sourcePath")] public string SourcePath { get; set; } = "";
        [DataMember(Name="authMode")] public string AuthMode { get; set; } = "windows";
        [DataMember(Name="username")] public string Username { get; set; } = "";
        [DataMember(Name="saveCredential")] public bool SaveCredential { get; set; } = true;
        [DataMember(Name="targetMode")] public string TargetMode { get; set; } = "desktop";
        [DataMember(Name="targetPath")] public string TargetPath { get; set; } = "";
        [DataMember(Name="scanIntervalSeconds")] public int ScanIntervalSeconds { get; set; } = 60;
        [DataMember(Name="includeSubfolders")] public bool IncludeSubfolders { get; set; }
        [DataMember(Name="overwriteUpdatedFiles")] public bool OverwriteUpdatedFiles { get; set; } = true;
        [DataMember(Name="autoStartOnLogin")] public bool AutoStartOnLogin { get; set; } = true;
        public bool Explicit => AuthMode == "explicit";
        public static string Desktop => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolderOption.DoNotVerify);
        public string Destination => TargetMode == "desktop" ? Desktop : TargetPath;
        public string CredentialTarget
        {
            get {
                using (var sha = SHA256.Create())
                {
                    var bytes = Encoding.UTF8.GetBytes((SourcePath ?? "").ToUpperInvariant() + "\0" + (Username ?? "").ToUpperInvariant());
                    return "PPT-Desktop-Sync:" + BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","");
                }
            }
        }
        private static bool InvalidUnc(string input)
        {
            if (string.IsNullOrWhiteSpace(input) || !input.StartsWith(@"\\",StringComparison.Ordinal) || input.StartsWith(@"\\?\",StringComparison.Ordinal) || input.StartsWith(@"\\.\",StringComparison.Ordinal)) return true;
            var segments=input.Substring(2).TrimEnd('\\').Split('\\');
            return segments.Length<2 || segments.Any(x=>string.IsNullOrWhiteSpace(x)||x=="."||x==".."||x.IndexOfAny(new[]{':','*','?','"','<','>','|','/'})>=0||x.EndsWith(" ",StringComparison.Ordinal)||x.EndsWith(".",StringComparison.Ordinal)||x.Any(char.IsControl));
        }
        internal void Validate()
        {
            if (SchemaVersion!=1) throw new ArgumentException("配置格式不受支持。");
            if (InvalidUnc(SourcePath)) throw new ArgumentException("请填写有效 UNC 路径，例如 \\\\server\\share\\PPT。");
            SourcePath=Path.GetFullPath(SourcePath.Trim()).TrimEnd('\\');
            if (AuthMode!="windows" && AuthMode!="explicit") throw new ArgumentException("认证方式不受支持。");
            if (Explicit && (string.IsNullOrWhiteSpace(Username)||Username.Length>256||Username.Any(char.IsControl))) throw new ArgumentException("请输入有效 SMB 用户名。");
            if (ScanIntervalSeconds<10||ScanIntervalSeconds>86400) throw new ArgumentException("扫描间隔须为 10–86400 秒。");
            if (TargetMode!="desktop" && TargetMode!="custom") throw new ArgumentException("目标类型不受支持。");
            var dest=Destination;
            if (string.IsNullOrWhiteSpace(dest)||!Path.IsPathRooted(dest)||dest.StartsWith(@"\\?\")||dest.StartsWith(@"\\.\")|| (dest.StartsWith(@"\\")?InvalidUnc(dest):dest.Length<3||dest[1]!=':'||dest[2]!='\\'))
                throw new ArgumentException("请选择有效的桌面或绝对目标目录。");
            if (TargetMode=="custom") TargetPath=Path.GetFullPath(dest);
            else TargetPath="";
            string target=Path.GetFullPath(Destination).TrimEnd('\\');
            if (string.Equals(target,SourcePath,StringComparison.OrdinalIgnoreCase)||target.StartsWith(SourcePath+"\\",StringComparison.OrdinalIgnoreCase)||SourcePath.StartsWith(target+"\\",StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("源与目标目录不能重叠。");
            if (!Explicit) { Username=""; SaveCredential=false; }
            else Username=Username.Trim();
        }
        public SyncOptions Options() => new SyncOptions(SourcePath,Destination,IncludeSubfolders,OverwriteUpdatedFiles);
    }

    internal static class AppFiles
    {
        public static readonly string DirectoryPath=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"PPT-Desktop-Sync");
        public static string ConfigPath => Path.Combine(DirectoryPath,"config.json");
        public static string StatePath => Path.Combine(DirectoryPath,"sync-state.json");
        public static string LogPath => Path.Combine(DirectoryPath,"sync.log");
        private static readonly object LogLock=new object();
        public static AppConfig Load() => AtomicJson.Read<AppConfig>(ConfigPath);
        public static void Save(AppConfig value) => AtomicJson.Write(ConfigPath,value);
        public static void Log(string message)
        {
            lock (LogLock) try
            {
                Directory.CreateDirectory(DirectoryPath);
                if (File.Exists(LogPath) && new FileInfo(LogPath).Length>1024*1024)
                {
                    string old=LogPath+".1";
                    if (File.Exists(old)) File.Delete(old);
                    File.Move(LogPath,old);
                }
                File.AppendAllText(LogPath,DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")+"  "+message+Environment.NewLine,new UTF8Encoding(false));
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        public static void AutoStart(bool enabled)
        {
            using (var key=Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
            {
                if(key==null) throw new InvalidOperationException();
                if(enabled) key.SetValue("PPT-Desktop-Sync","\""+System.Windows.Forms.Application.ExecutablePath+"\" --startup");
                else key.DeleteValue("PPT-Desktop-Sync",false);
            }
        }
    }
}
