using System.Diagnostics;
using System.IO;
using System.Text;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace JellBell.Editor;

internal static class TrustedCSharpRunner
{
    internal const int SourceLimit = 128 * 1024;
    internal const int OutputLimit = 64 * 1024;
    private const int BuildOutputLimit = 128 * 1024;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly Regex SdkLine = new(@"^10\.[0-9]+\.[0-9]+ \[.+\]$", RegexOptions.CultureInvariant);
    private static readonly Regex ScriptName = new(@"^[A-Za-z0-9][A-Za-z0-9_-]{0,63}\.cs$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    internal sealed record Selection(string DotNet, string Source);
    internal sealed record ReviewedSource(string Text, string Sha256);

    internal static Selection ValidateSelection(string dotnetPath, string projectDirectory, string sourcePath)
    {
        if (!Path.IsPathFullyQualified(dotnetPath) || !Path.IsPathFullyQualified(projectDirectory) || !Path.IsPathFullyQualified(sourcePath))
            throw new ArgumentException("Select the SDK and C# source using their full local paths.");
        var sdk = Path.GetFullPath(dotnetPath);
        var source = Path.GetFullPath(sourcePath);
        var project = Path.TrimEndingDirectorySeparator(Path.GetFullPath(projectDirectory));
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        string expectedHost = OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet";
        if (!string.Equals(Path.GetFileName(sdk), expectedHost, comparison))
            throw new ArgumentException("Select the official .NET SDK's " + expectedHost + ".");
        if (OperatingSystem.IsWindows() && (new Uri(sdk).IsUnc || new Uri(project).IsUnc || new Uri(source).IsUnc))
            throw new ArgumentException("Use a locally installed SDK and a local project, not a network path.");
        string scripts = Path.Combine(project,"Scripts");
        if (!string.Equals(Path.GetDirectoryName(source), scripts, comparison)
            || !ScriptName.IsMatch(Path.GetFileName(source))
            || IsReservedDevice(Path.GetFileNameWithoutExtension(source)))
            throw new ArgumentException("Choose a single project-authored .cs file directly inside this project's Scripts folder.");
        RequireRegularPath(project, directory: true);
        RequireRegularPath(sdk, directory: false);
        RequireRegularPath(source, directory: false);
        return new(sdk, source);
    }

    internal static async Task<ReviewedSource> CaptureSourceAsync(string dotnetPath,string projectDirectory,string sourcePath,
        CancellationToken cancellation = default)
    {
        var selected=ValidateSelection(dotnetPath,projectDirectory,sourcePath);
        var bytes=await ReadSource(selected.Source,cancellation).ConfigureAwait(false);
        return new(Decode(bytes),Convert.ToHexStringLower(SHA256.HashData(bytes)));
    }

    internal static async Task<string> RunAsync(string dotnetPath, string projectDirectory, string sourcePath,
        string expectedSha256, CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        var selected = ValidateSelection(dotnetPath, projectDirectory, sourcePath);
        if (expectedSha256.Length != 64 || !expectedSha256.All(Uri.IsHexDigit))
            throw new ArgumentException("Review the exact script source before compiling.",nameof(expectedSha256));
        byte[] source = await ReadSource(selected.Source, cancellation).ConfigureAwait(false);
        if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(source),Convert.FromHexString(expectedSha256)))
            throw new IOException("The C# script changed after review. Review the updated source before compiling.");
        var temporary = Directory.CreateTempSubdirectory("JellBell-CSharp-").FullName;
        try
        {
            RequireRegularPath(temporary, directory: true);
            var env = BuildEnvironment(temporary, selected.DotNet);
            var sdkResult = await Execute(selected.DotNet, temporary, env, ["--list-sdks"], TimeSpan.FromSeconds(10),
                16 * 1024, cancellation).ConfigureAwait(false);
            string? sdk = sdkResult.Text.Replace("\r", "", StringComparison.Ordinal).Split('\n')
                .Where(line => SdkLine.IsMatch(line)).Select(line => line.Split(' ')[0])
                .OrderByDescending(Version.Parse).FirstOrDefault();
            if (sdkResult.ExitCode != 0 || sdk is null)
                throw new InvalidOperationException("This dotnet host does not have a stable .NET 10 SDK installed. Install the SDK, not just the Desktop Runtime.");
            await File.WriteAllTextAsync(Path.Combine(temporary,"global.json"),
                "{\"sdk\":{\"version\":\""+sdk+"\",\"rollForward\":\"disable\",\"allowPrerelease\":false}}", Utf8, cancellation).ConfigureAwait(false);
            await File.WriteAllBytesAsync(Path.Combine(temporary,"Script.cs"), source, cancellation).ConfigureAwait(false);
            await File.WriteAllTextAsync(Path.Combine(temporary,"Script.csproj"), Project, Utf8, cancellation).ConfigureAwait(false);
            await File.WriteAllTextAsync(Path.Combine(temporary,"NuGet.Config"), NuGet, Utf8, cancellation).ConfigureAwait(false);
            var common = new[] { "-p:ImportDirectoryBuildProps=false", "-p:ImportDirectoryBuildTargets=false", "-p:ImportDirectoryPackagesProps=false" };

            var restored = await Execute(selected.DotNet, temporary, env,
                ["restore", "Script.csproj", "--configfile", "NuGet.Config", "--disable-build-servers", "--verbosity", "quiet", ..common],
                TimeSpan.FromSeconds(40), BuildOutputLimit, cancellation).ConfigureAwait(false);
            EnsureSuccess(restored,"Preparing the offline script project");

            var built = await Execute(selected.DotNet, temporary, env,
                ["build", "Script.csproj", "--no-restore", "--disable-build-servers", "--nologo", "--verbosity", "quiet",
                    "-c", "Release", "-o", "compiled", ..common],
                TimeSpan.FromSeconds(45), BuildOutputLimit, cancellation).ConfigureAwait(false);
            EnsureSuccess(built,"C# compilation");

            var assembly = Path.Combine(temporary, "compiled", "JellBell.LocalScript.dll");
            RequireRegularPath(assembly, directory: false);
            var result = await Execute(selected.DotNet, temporary, RunEnvironment(temporary),
                ["exec", assembly], TimeSpan.FromSeconds(5), OutputLimit, cancellation).ConfigureAwait(false);
            EnsureSuccess(result,"C# script");
            if (string.IsNullOrWhiteSpace(result.Text))
                throw new InvalidDataException("The C# script did not print any scene data.");
            return result.Text;
        }
        finally
        {
            try { RequireRegularPath(temporary, directory: true); Directory.Delete(temporary, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static async Task<byte[]> ReadSource(string path, CancellationToken ct)
    {
        using var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, useAsync: true);
        if (source.Length is <=0 or >SourceLimit) throw new InvalidDataException("The script must be a UTF-8 text file between 1 byte and 128 KiB.");
        var data = new byte[(int)source.Length];
        await source.ReadExactlyAsync(data, ct).ConfigureAwait(false);
        if (source.ReadByte() != -1 || data.Contains((byte)0))
            throw new InvalidDataException("The script changed or is not a supported UTF-8 text file.");
        _ = Decode(data);
        return data;
    }

    private static async Task<ProcessResult> Execute(string sdk, string directory, Dictionary<string,string> env,
        IReadOnlyList<string> args, TimeSpan time, int outputLimit, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(time);
        using var outputExceeded = new CancellationTokenSource();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token, outputExceeded.Token);
        var info = new ProcessStartInfo(sdk)
        {
            WorkingDirectory = directory, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true
        };
        info.Environment.Clear();
        foreach (var (key,value) in env) info.Environment[key] = value;
        foreach (var arg in args) info.ArgumentList.Add(arg);
        using var process = Process.Start(info) ?? throw new InvalidOperationException("The selected dotnet host could not be started.");
        process.StandardInput.Close(); // Script never receives the host's terminal or account data.
        try
        {
            var stdout = ReadOutput(process.StandardOutput.BaseStream, outputLimit, outputExceeded, stop.Token);
            var stderr = ReadOutput(process.StandardError.BaseStream, outputLimit, outputExceeded, stop.Token);
            await Task.WhenAll(stdout, stderr, process.WaitForExitAsync(stop.Token)).ConfigureAwait(false);
            return new(process.ExitCode, Decode(stdout.Result), Decode(stderr.Result));
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            if (outputExceeded.IsCancellationRequested)
                throw new InvalidDataException("The dotnet subprocess exceeded its output limit. No scene data was applied.");
            throw new TimeoutException("The dotnet subprocess exceeded its time limit. No scene data was applied.");
        }
        finally
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    using var killTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                    await process.WaitForExitAsync(killTimeout.Token).ConfigureAwait(false);
                }
            }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or OperationCanceledException
                or NotSupportedException or AggregateException) { }
        }
    }

    private static async Task<byte[]> ReadOutput(Stream input, int limit, CancellationTokenSource overflow, CancellationToken ct)
    {
        var buffer = new byte[4096];
        using var data = new MemoryStream();
        while (true)
        {
            int count = await input.ReadAsync(buffer.AsMemory(), ct).ConfigureAwait(false);
            if (count == 0) return data.ToArray();
            if (data.Length + count > limit)
            {
                overflow.Cancel();
                throw new OperationCanceledException(ct);
            }
            data.Write(buffer,0,count);
        }
    }

    private static Dictionary<string,string> RunEnvironment(string temporary)
    {
        var env = new Dictionary<string,string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (string name in new[] {"SystemRoot","WINDIR","SystemDrive","ComSpec","PATHEXT"})
            if (Environment.GetEnvironmentVariable(name) is { } value) env[name] = value;
        env["DOTNET_NOLOGO"] = "1";
        env["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        env["DOTNET_CLI_HOME"] = temporary;
        env["TMP"] = temporary; env["TEMP"] = temporary; env["TMPDIR"] = temporary;
        return env;
    }

    private static Dictionary<string,string> BuildEnvironment(string temporary, string sdk)
    {
        var env = RunEnvironment(temporary);
        env["HOME"] = temporary; env["USERPROFILE"] = temporary;
        // NuGet on Windows requires these paths even when all package sources are disabled.
        // Use empty job-local locations rather than restoring the caller's profile or config.
        if (OperatingSystem.IsWindows())
        {
            string common=Directory.CreateDirectory(Path.Combine(temporary,"windows-profile","Common")).FullName;
            env["ProgramData"]=common;env["ALLUSERSPROFILE"]=common;
            env["APPDATA"]=Directory.CreateDirectory(Path.Combine(temporary,"windows-profile","Roaming")).FullName;
            env["LOCALAPPDATA"]=Directory.CreateDirectory(Path.Combine(temporary,"windows-profile","Local")).FullName;
            // NuGet's machine-wide defaults path uses ProgramFiles(x86), falling back to ProgramFiles.
            // Make both point at empty staging paths, not machine-wide package configuration.
            env["ProgramFiles"]=Directory.CreateDirectory(Path.Combine(temporary,"windows-profile","ProgramFiles")).FullName;
            env["ProgramFiles(x86)"]=Directory.CreateDirectory(Path.Combine(temporary,"windows-profile","ProgramFilesX86")).FullName;
        }
        env["NUGET_PACKAGES"] = Path.Combine(temporary, "packages");
        env["NUGET_HTTP_CACHE_PATH"] = Path.Combine(temporary, "http-cache");
        env["MSBUILDDISABLENODEREUSE"] = "1";
        env["PATH"] = OperatingSystem.IsWindows()
            ? string.Join(Path.PathSeparator, new[] { Path.GetDirectoryName(sdk)!, Environment.SystemDirectory })
            : "/usr/bin:/bin";
        return env;
    }

    private static void RequireRegularPath(string path, bool directory)
    {
        // Check the entire chain, not merely the file itself.
        for (string? current = path; current is not null; current = Path.GetDirectoryName(current))
        {
            var attrs = File.GetAttributes(current);
            if ((attrs & FileAttributes.ReparsePoint) != 0 || ((attrs & FileAttributes.Directory) != 0) != directory)
                throw new IOException("The selected path must exist locally and may not contain links or junctions.");
            directory = true;
        }
    }

    private static bool IsReservedDevice(string n)
    {
        string x = n.ToUpperInvariant();
        return x is "CON" or "NUL" or "PRN" or "AUX" ||
            x.Length == 4 && (x.StartsWith("COM", StringComparison.Ordinal) || x.StartsWith("LPT", StringComparison.Ordinal)) &&
            x[3] is >= '1' and <= '9';
    }

    private static string Decode(byte[] input)
    {
        try { return Utf8.GetString(input).TrimStart('\uFEFF'); }
        catch (DecoderFallbackException e) { throw new InvalidDataException("The script input/output must use UTF-8.",e); }
    }

    private static void EnsureSuccess(ProcessResult result, string step)
    {
        if (result.ExitCode == 0) return;
        string raw = string.IsNullOrWhiteSpace(result.Error) ? result.Text : result.Error;
        string message = new string(raw.Where(c => !char.IsControl(c) || c is '\n' or '\t').Take(1400).ToArray()).Trim();
        throw new InvalidOperationException($"{step} failed (exit {result.ExitCode})." + (message.Length == 0 ? "" : "\n" + message));
    }

    private sealed record ProcessResult(int ExitCode,string Text,string Error);

    private const string Project = """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <OutputType>Exe</OutputType>
            <TargetFramework>net10.0</TargetFramework>
            <AssemblyName>JellBell.LocalScript</AssemblyName>
            <UseAppHost>false</UseAppHost>
            <ImplicitUsings>enable</ImplicitUsings>
            <Nullable>enable</Nullable>
            <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
            <NuGetAudit>false</NuGetAudit>
            <UseSharedCompilation>false</UseSharedCompilation>
          </PropertyGroup>
          <ItemGroup><Compile Include="Script.cs" /></ItemGroup>
        </Project>
        """;

    private const string NuGet = """
        <?xml version="1.0" encoding="utf-8"?>
        <configuration><packageSources><clear /></packageSources><fallbackPackageFolders><clear /></fallbackPackageFolders></configuration>
        """;
}
