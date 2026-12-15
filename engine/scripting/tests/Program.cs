using JellBell.Editor;
string testRoot = Directory.CreateTempSubdirectory("JellBell-CSharp-tests-").FullName;
try
{
    string project = Path.Combine(testRoot,"Project with Spaces");
    string scripts = Directory.CreateDirectory(Path.Combine(project,"Scripts")).FullName;
    string source = Path.Combine(scripts,"scatter.cs");
    File.Copy(args[1],source);
    Task<TrustedCSharpRunner.ReviewedSource> Capture(string file) => TrustedCSharpRunner.CaptureSourceAsync(args[0],project,file);
    async Task<string> Run() => await TrustedCSharpRunner.RunAsync(args[0],project,source,(await Capture(source)).Sha256);
    var reviewed=await Capture(source);
    var result = ScriptSceneCommands.Parse(await TrustedCSharpRunner.RunAsync(args[0],project,source,reviewed.Sha256));
    Check(result.Count == 5 && result.All(x => x.Op == ScriptSceneOp.Spawn) &&
        result[4].Name == "Script Platform 5" && Math.Abs(result[4].X - 1.7)<1e-10,"actual C# loop returns bounded scene operations");
    Check(!Directory.GetFiles(project).Any() && Directory.GetFiles(scripts).SequenceEqual(new[] { source }),"runner only reads project source");
    var parsed = ScriptSceneCommands.Parse("""{"commands":[{"op":"translate","name":"a","x":1,"y":2,"z":0},{"op":"rotate","name":"a","degrees":45},{"op":"color","name":"a","color":"#FADE00"}]}""");
    Check(parsed[0].Y==2 && parsed[1].Degrees==45 && parsed[2].Color=="#FADE00","all typed operation fields");
    foreach(string raw in new [] {
        """{"commands":[]}""",
        """{"commands":[{"op":"color","name":"x","color":"#GGGGGG"}]}""",
        """{"commands":[{"op":"color","name":"x","color":"#FFFFFF","color":"#001122"}]}""",
        """{"commands":[{"op":"rotate","name":"x","degrees":1e10000}]}""",
        """{"commands":[{"op":"translate","name":"x","x":0,"y":0,"z":"0"}]}""",
        """{"commands":[{"op":"exec","name":"x"}]}""",
        """{"commands":[{"op":"rotate","name":"x","degrees":1,"path":"abc"}]}""",
        """{"commands":[{"op":"color","name":"x","color":"#FFFFFF"}],"commands":[]}"""
    }) await Expect<InvalidDataException>(() => Task.FromResult(ScriptSceneCommands.Parse(raw)));
    string outside = Path.Combine(project,"outside.cs"); File.Copy(source,outside);
    await Expect<ArgumentException>(() => Capture(outside));
    if (!OperatingSystem.IsWindows())
    {
        string link = Path.Combine(scripts,"linked.cs"); File.CreateSymbolicLink(link,outside);
        await Expect<IOException>(() => Capture(link));
    }
    File.WriteAllText(source,"This does not compile.");
    await Expect<IOException>(() => TrustedCSharpRunner.RunAsync(args[0],project,source,reviewed.Sha256));
    await Expect<InvalidOperationException>(() => Run());
    File.WriteAllText(source,"while(true) Console.WriteLine(new string('X', 4096));");
    await Expect<InvalidDataException>(() => Run());
    File.WriteAllText(source,"Thread.Sleep(30000);");
    await Expect<TimeoutException>(() => Run());
    using var cancel = new CancellationTokenSource(); cancel.Cancel();
    await Expect<OperationCanceledException>(() => TrustedCSharpRunner.RunAsync(args[0],project,source,reviewed.Sha256,cancel.Token));
    Console.WriteLine("C# subprocess compilation, strict scene parser, scope, output limits, timeout and cancellation passed.");
}
finally { Directory.Delete(testRoot,true); }

static async Task Expect<T>(Func<Task> action) where T:Exception
{
    try { await action(); }
    catch(T) { return; }
    throw new Exception("Expected "+typeof(T).Name);
}

static void Check(bool passed,string reason) { if(!passed) throw new Exception(reason); }
