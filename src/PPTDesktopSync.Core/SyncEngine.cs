using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace PPTDesktopSync.Core
{
    public sealed record SyncOptions(string Source, string Target, bool IncludeSubfolders, bool OverwriteUpdatedFiles);
    public sealed class SyncResult
    {
        public int Copied, Skipped, Conflicts, Errors;
    }

    [DataContract]
    public sealed class FileStamp
    {
        [DataMember] public long Size { get; set; }
        [DataMember] public long Ticks { get; set; }
        [DataMember] public string Hash { get; set; } = "";
        public bool Same(FileStamp other) => Size == other.Size && Ticks == other.Ticks;
        public static FileStamp Read(string path)
        {
            var file = new FileInfo(path);
            if (!file.Exists || (file.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("File unavailable or reparse point.");
            return new FileStamp { Size=file.Length, Ticks=file.LastWriteTimeUtc.Ticks };
        }
    }

    [DataContract]
    public sealed class SyncEntry
    {
        [DataMember] public FileStamp Source { get; set; } = new FileStamp();
        [DataMember] public FileStamp Target { get; set; } = new FileStamp();
    }

    public static class AtomicJson
    {
        private static DataContractJsonSerializer Serializer(Type t) => new DataContractJsonSerializer(t,
            new DataContractJsonSerializerSettings { UseSimpleDictionaryFormat = true });
        public static T Read<T>(string path) where T : new()
        {
            if (!File.Exists(path)) return new T();
            using (var file = File.OpenRead(path))
                return (T)(Serializer(typeof(T)).ReadObject(file) ?? throw new SerializationException());
        }
        public static void Write<T>(string path, T value)
        {
            string parent = Path.GetDirectoryName(Path.GetFullPath(path))!;
            Directory.CreateDirectory(parent);
            string temp = Path.Combine(parent, "." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    Serializer(typeof(T)).WriteObject(file, value);
                    file.Flush(true);
                }
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }

    public sealed class SyncEngine
    {
        private readonly string statePath;
        private readonly Action<string> log;
        private readonly TimeSpan stabilityWindow;
        private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
        private static readonly HashSet<string> Extensions = new HashSet<string>(new[] { ".ppt", ".pptx", ".pps", ".ppsx" }, Names);
        public SyncEngine(string statePath, Action<string> log, TimeSpan? stabilityWindow = null)
        {
            this.statePath = statePath;
            this.log = log;
            this.stabilityWindow = stabilityWindow ?? TimeSpan.FromMilliseconds(1000);
        }
        private static string Full(string p)
        {
            string full = Path.GetFullPath(p);
            string root = Path.GetPathRoot(full)!;
            return full.Length == root.Length ? full : full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        private static string Prefix(string p) => p.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal) ? p : p + Path.DirectorySeparatorChar;
        private static bool Inside(string path, string root) => Names.Equals(path,root) || path.StartsWith(Prefix(root), StringComparison.OrdinalIgnoreCase);
        private static string SafeRelative(string full, string root)
        {
            if (Names.Equals(full, root) || !Inside(full, root)) throw new IOException("Path outside root.");
            return full.Substring(Prefix(root).Length);
        }
        private static bool ExistsAny(string p)
        {
            try { File.GetAttributes(p); return true; }
            catch (FileNotFoundException) { return false; }
            catch (DirectoryNotFoundException) { return false; }
        }
        private static bool Reparse(string p) => (File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0;
        private static string Hash(Stream input)
        {
            using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "");
        }
        private static string Key(string source, string target, string relative)
        {
            using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(
                source.ToUpperInvariant() + "\0" + target.ToUpperInvariant() + "\0" + relative.ToUpperInvariant()))).Replace("-", "");
        }
        private static string Name(string relative) => new string(relative.Select(c => char.IsControl(c) ? '?' : c).ToArray());
        private static bool Eligible(string name) => !Path.GetFileName(name).StartsWith("~$", StringComparison.Ordinal) && Extensions.Contains(Path.GetExtension(name));
        private static void SafeParents(string root, string file, bool create)
        {
            var relative = SafeRelative(file, root);
            var parent = root;
            var parts = relative.Split(new[] {Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar}, StringSplitOptions.RemoveEmptyEntries);
            for (int i=0;i<parts.Length-1;i++)
            {
                parent = Path.Combine(parent, parts[i]);
                if (ExistsAny(parent))
                {
                    if (Reparse(parent) || !Directory.Exists(parent)) throw new IOException("Unsafe subdirectory.");
                }
                else if (create) Directory.CreateDirectory(parent);
                else throw new DirectoryNotFoundException();
            }
        }
        private List<Tuple<string,FileStamp>> Scan(string root, bool recursive, SyncResult result, CancellationToken ct)
        {
            var files = new List<Tuple<string,FileStamp>>();
            var todo = new Stack<string>(); todo.Push(root);
            while (todo.Count > 0)
            {
                ct.ThrowIfCancellationRequested();
                string dir = todo.Pop();
                if (!Names.Equals(dir,root) && Reparse(dir)) continue;
                string[] entries;
                try { entries = Directory.GetFileSystemEntries(dir); }
                catch (Exception e) when (!Names.Equals(dir,root) && (e is IOException || e is UnauthorizedAccessException))
                { result.Errors++; log("跳过无法访问的子目录：" + Name(SafeRelative(dir,root))); continue; }
                foreach (var entry in entries)
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        var attr=File.GetAttributes(entry);
                        if ((attr & FileAttributes.ReparsePoint)!=0) { result.Skipped++; continue; }
                        if ((attr & FileAttributes.Directory)!=0) { if (recursive) todo.Push(entry); continue; }
                        if (Eligible(entry)) files.Add(Tuple.Create(Full(entry),FileStamp.Read(entry)));
                    }
                    catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                    { result.Errors++; log("无法读取：" + Name(Path.GetFileName(entry))); }
                }
            }
            return files;
        }
        public SyncResult Run(SyncOptions options, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var source = Full(options.Source); var target = Full(options.Target);
            if (Inside(target,source) || Inside(source,target)) throw new ArgumentException("源和目标目录不得重叠。");
            // Windows GetFileAttributes fails on the UNC share root itself.
            // The selected share is explicit; inspect every child and subfolder instead.
            bool shareRoot = source.StartsWith(@"\\",StringComparison.Ordinal)
                && source.Substring(2).TrimEnd('\\').Split('\\').Length == 2;
            if (!shareRoot && Reparse(source)) throw new IOException("Source root is a reparse point.");
            var result = new SyncResult();
            Dictionary<string,SyncEntry> ledger;
            try { ledger = AtomicJson.Read<Dictionary<string,SyncEntry>>(statePath); }
            catch (Exception e) when (e is SerializationException || e is System.Xml.XmlException || e is IOException)
            { log("同步状态损坏或不可读；保守保护现有桌面文件。"); ledger = new Dictionary<string,SyncEntry>(); }
            Directory.CreateDirectory(target);
            // Desktop may be redirected, but never follow links under either selected root.
            var candidates = Scan(source, options.IncludeSubfolders, result, ct);
            if (candidates.Count > 0 && ct.WaitHandle.WaitOne(stabilityWindow)) ct.ThrowIfCancellationRequested();
            foreach (var group in candidates.GroupBy(x => SafeRelative(x.Item1,source),Names))
            {
                ct.ThrowIfCancellationRequested();
                string relative=group.Key;
                if (group.Count()!=1) { result.Conflicts++; log("大小写冲突：" + Name(relative)); continue; }
                var item=group.First(); var from=item.Item1;
                string to=Full(Path.Combine(target,relative)); string? tmp=null;
                try
                {
                    if (!Inside(to,target) || Names.Equals(to,target)) throw new IOException("Path outside target.");
                    SafeParents(source,from,false);
                    FileStamp sourceNow=FileStamp.Read(from);
                    if (!sourceNow.Same(item.Item2)) { result.Skipped++; continue; }
                    SafeParents(target,to,true);
                    string key=Key(source,target,relative);
                    ledger.TryGetValue(key,out var old);
                    FileStamp? local=null;
                    if (ExistsAny(to))
                    {
                        if (Reparse(to) || !File.Exists(to) || old==null || old.Source==null || old.Target==null)
                        { result.Conflicts++; log("保留已有本地文件：" + Name(relative)); continue; }
                        local=FileStamp.Read(to);
                        if (!local.Same(old.Target))
                        { result.Conflicts++; log("保留本地修改：" + Name(relative)); continue; }
                        if (sourceNow.Same(old.Source)) { result.Skipped++; continue; }
                        if (!options.OverwriteUpdatedFiles) { result.Skipped++; continue; }
                        using (var input=File.Open(to,FileMode.Open,FileAccess.Read,FileShare.Read))
                            if (Hash(input)!=old.Target.Hash) { result.Conflicts++; log("保留本地修改：" + Name(relative)); continue; }
                    }
                    tmp=Path.Combine(Path.GetDirectoryName(to)!, "." + Guid.NewGuid().ToString("N") + ".pptsync.tmp");
                    string contentHash;
                    using (var input=new FileStream(from,FileMode.Open,FileAccess.Read,FileShare.Read))
                    using (var output=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                    using (var sha=SHA256.Create())
                    {
                        var buffer=new byte[128*1024]; int count; long total=0;
                        while ((count=input.Read(buffer,0,buffer.Length))>0)
                        {
                            ct.ThrowIfCancellationRequested();
                            output.Write(buffer,0,count); sha.TransformBlock(buffer,0,count,buffer,0); total+=count;
                        }
                        sha.TransformFinalBlock(Array.Empty<byte>(),0,0);
                        contentHash=BitConverter.ToString(sha.Hash!).Replace("-","");
                        output.Flush(true);
                        if (total!=sourceNow.Size || !FileStamp.Read(from).Same(sourceNow)) { result.Skipped++; continue; }
                    }
                    ct.ThrowIfCancellationRequested();
                    File.SetLastWriteTimeUtc(tmp,new DateTime(sourceNow.Ticks,DateTimeKind.Utc));
                    SafeParents(target,to,false);
                    if (local==null)
                    {
                        // File.Move without overwrite fails if another app creates the file.
                        File.Move(tmp,to);
                    }
                    else
                    {
                        // Recheck actual local content immediately before atomic replacement.
                        if (!ExistsAny(to) || !FileStamp.Read(to).Same(local)) { result.Conflicts++; continue; }
                        using (var input=File.Open(to,FileMode.Open,FileAccess.Read,FileShare.Read))
                            if (Hash(input)!=old!.Target.Hash) { result.Conflicts++; continue; }
                        File.Replace(tmp,to,null);
                    }
                    tmp=null;
                    var saved=FileStamp.Read(to); saved.Hash=contentHash;
                    ledger[key]=new SyncEntry { Source=sourceNow,Target=saved };
                    AtomicJson.Write(statePath,ledger);
                    result.Copied++; log("已同步：" + Name(relative));
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is SerializationException)
                { result.Errors++; log("文件暂未同步（" + e.GetType().Name + "，" + (e.HResult & 0xffff) + "）：" + Name(relative)); }
                finally { if (tmp!=null) try { File.Delete(tmp); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
            }
            return result;
        }
    }
}

#if NETFRAMEWORK
namespace System.Runtime.CompilerServices { internal static class IsExternalInit {} }
#endif
