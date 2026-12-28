using PPTDesktopSync.Core;

static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }
var root = Path.Combine(Path.GetTempPath(), "ppt-sync-tests-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try
{
    var source = Directory.CreateDirectory(Path.Combine(root, "source")).FullName;
    var dest = Directory.CreateDirectory(Path.Combine(root, "desktop")).FullName;
    var state = Path.Combine(root, "state.json");
    var engine = new SyncEngine(state, _ => {}, TimeSpan.Zero);
    var options = new SyncOptions(source, dest, false, true);
    string S(string name) => Path.Combine(source, name);
    string D(string name) => Path.Combine(dest, name);
    void Write(string name, string content) { File.WriteAllText(S(name), content); File.SetLastWriteTimeUtc(S(name), DateTime.UtcNow.AddSeconds(-5)); }
    Write("slides.PPTX", "original");
    Write("show.pps", "show");
    Write("~$temporary.pptx", "ignore");
    Write("other.txt", "ignore");
    Write("already.ppt", "remote");
    File.WriteAllText(D("already.ppt"), "local");
    Directory.CreateDirectory(S("sub"));
    Write("sub/slides.PPTX", "nested");
    var result = engine.Run(options, CancellationToken.None);
    Assert(result.Copied == 2 && result.Conflicts == 1, "new and unknown local conflict");
    Assert(File.ReadAllText(D("slides.PPTX")) == "original", "content");
    Assert(File.ReadAllText(D("already.ppt")) == "local", "never overwrite unknown file");
    Assert(!File.Exists(D("~$temporary.pptx")) && !File.Exists(D("other.txt")) && !File.Exists(D("sub/slides.PPTX")), "filter and nonrecursive");
    Assert(engine.Run(options, CancellationToken.None).Copied == 0, "unchanged skipped");
    Write("slides.PPTX", "updated longer");
    Assert(engine.Run(options with {OverwriteUpdatedFiles=false}, CancellationToken.None).Copied == 0, "overwrite disabled");
    Assert(engine.Run(options, CancellationToken.None).Copied == 1, "updated source copied");
    Assert(File.ReadAllText(D("slides.PPTX")) == "updated longer", "updated content");
    var time = File.GetLastWriteTimeUtc(D("slides.PPTX"));
    File.WriteAllText(D("slides.PPTX"), "modified local");
    File.SetLastWriteTimeUtc(D("slides.PPTX"), time);
    Write("slides.PPTX", "source changed again");
    Assert(engine.Run(options, CancellationToken.None).Conflicts >= 2, "local edit protected even with same size/time");
    Assert(File.ReadAllText(D("slides.PPTX")) == "modified local", "local edit unchanged");
    File.Delete(D("slides.PPTX"));
    Assert(engine.Run(options, CancellationToken.None).Copied == 1, "deleted desktop file restored");
    File.Delete(S("slides.PPTX"));
    engine.Run(options, CancellationToken.None);
    Assert(File.Exists(D("slides.PPTX")), "source deletion never deletes local");
    Assert(engine.Run(options with {IncludeSubfolders=true}, CancellationToken.None).Copied == 1, "recursive copy");
    Assert(File.ReadAllText(D("sub/slides.PPTX")) == "nested", "relative paths preserved");
    using var cts = new CancellationTokenSource(); cts.Cancel();
    try { engine.Run(options, cts.Token); throw new Exception("cancel not honored"); }
    catch (OperationCanceledException) { }
    Assert(!Directory.EnumerateFiles(dest, "*.pptsync.tmp", SearchOption.AllDirectories).Any(), "no temporary residuals");
    try { engine.Run(options with {Target=Path.Combine(source, "bad")}, CancellationToken.None); throw new Exception("overlap accepted"); }
    catch (ArgumentException) { }
    // Cancellation during the stable-file window must not leave a partially copied PPT.
    Write("cancel.pptx","cancel me");
    using (var during = new CancellationTokenSource(50)) {
        var slow = new SyncEngine(state, _ => {}, TimeSpan.FromSeconds(5));
        try { slow.Run(options,during.Token); throw new Exception("mid-scan cancellation ignored"); }
        catch(OperationCanceledException) { }
    }
    Assert(!File.Exists(D("cancel.pptx")), "cancelled scan did not publish new file");
    File.Delete(S("cancel.pptx"));
    // Persisted state is isolated by source and target, and a malformed ledger fails closed.
    var source2 = Directory.CreateDirectory(Path.Combine(root, "source2")).FullName;
    File.WriteAllText(Path.Combine(source2,"show.pps"), "different");
    Assert(engine.Run(options with {Source=source2}, CancellationToken.None).Conflicts == 1, "source profile collision protected");
    File.WriteAllText(state, "invalid");
    Assert(engine.Run(options, CancellationToken.None).Conflicts >= 1, "corrupt state conservatively protects local files");
    if (!OperatingSystem.IsWindows()) {
        File.CreateSymbolicLink(S("link.ppt"), D("already.ppt"));
        Assert(engine.Run(options, CancellationToken.None).Copied == 0, "source symlink ignored");
        Assert(!File.Exists(D("link.ppt")), "symlink not followed");
        var external=Directory.CreateDirectory(Path.Combine(root,"external")).FullName;
        Directory.CreateDirectory(S("linked"));
        Write("linked/unsafe.pptx","not outside");
        Directory.CreateSymbolicLink(D("linked"),external);
        var safe=engine.Run(options with {IncludeSubfolders=true},CancellationToken.None);
        Assert(safe.Errors>=1&&!File.Exists(Path.Combine(external,"unsafe.pptx")),"destination symlink blocked");
    }
    Console.WriteLine("All portable synchronization scenarios passed.");
}
finally { Directory.Delete(root, true); }
