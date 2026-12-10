using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using MelonLoader.Modules;

namespace DarkestDays.Compatibility;

// MelonLoader 0.7.3 calls Run before loading its generated game assemblies.
public sealed class Generator : MelonModule
{
    private const string UnityHash = "0E6FFD6F15F18253E136686D4B8FCEDA1E4CAE57B02EA78EA53B465376CF8FB6";
    private const string UnityUrl = "https://github.com/LavaGang/MelonLoader.UnityDependencies/releases/download/6000.6.10/Managed.zip";

    private void Log(string message)
    {
        if (LoggerInstance != null) LoggerInstance.Msg(message);
        else Console.WriteLine(message);
    }

    private int Run()
    {
        try
        {
            var folder = new FileInfo(typeof(Generator).Assembly.Location).Directory!;
            var loader = folder.Parent!.Parent!;
            var root = loader.Parent!.FullName;
            var data = Path.Combine(root, "IntoTheDeadOurDarkestDays_Data");
            var binary = Path.Combine(root, "GameAssembly.dll");
            var meta = Path.Combine(data, "il2cpp_data", "Metadata", "global-metadata.dat");
            var version = FileVersionInfo.GetVersionInfo(Path.Combine(root, "UnityPlayer.dll")).ProductVersion;
            if (version?.Split(' ')[0] != "6000.6.10f1" || !File.Exists(meta))
                throw new InvalidOperationException("This generator requires Into the Dead: Our Darkest Days on Unity 6000.6.10f1.");
            var target = Path.Combine(loader.FullName, "Il2CppAssemblies");
            var cache = Path.Combine(folder.FullName, "DDT.generated");
            var key = "019-1/" + Hash(binary) + "/" + Hash(meta);
            if (File.Exists(cache) && Valid(target, key, File.ReadAllLines(cache)))
            {
                Log("Local references are up to date.");
                return 0;
            }

            var stage = Directory.CreateDirectory(Path.Combine(folder.FullName, "work-" + Guid.NewGuid().ToString("N"))).FullName;
            try
            {
                var pack = Path.Combine(folder.FullName, "Managed-6000.6.10.zip");
                if (!File.Exists(pack) || Hash(pack) != UnityHash)
                {
                    Log("Downloading Unity 6000.6.10 reference libraries...");
                    var temp = Path.Combine(stage, "Managed.zip");
                    using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
                    http.DefaultRequestHeaders.UserAgent.ParseAdd("DarkestDaysTweaks/0.1.9");
                    File.WriteAllBytes(temp, http.GetByteArrayAsync(UnityUrl).GetAwaiter().GetResult());
                    if (Hash(temp) != UnityHash) throw new InvalidDataException("Unity reference checksum mismatch.");
                    File.Move(temp, pack, true);
                }

                var unity = Path.Combine(stage, "Unity");
                var input = Path.Combine(stage, "Input");
                var output = Path.Combine(stage, "Output");
                ZipFile.ExtractToDirectory(pack, unity);
                Log("Reading local game metadata. First launch may take several minutes.");
                Execute(stage, Path.Combine(folder.FullName, "Cpp2IL", "Cpp2IL.exe"),
                    "--game-path", root, "--use-processor", "attributeanalyzer", "attributeinjector",
                    "--output-as", "dummydll", "--output-to", input);
                Log("Generating local IL2CPP references...");
                var dotnet = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet", "dotnet.exe");
                Execute(stage, dotnet, Path.Combine(folder.FullName, "DDT", "Il2CppInterop.CLI.dll"), "generate",
                    "--input", input, "--output", output, "--unity", unity, "--game-assembly", binary,
                    "--use-opt-out-prefixing", "--dont-add-prefix-to", "Unity", "--dont-add-prefix-to", "Assembly-CSharp");
                var manifest = new[] {key}.Concat(Directory.GetFiles(output).Select(f => new FileInfo(f).Length + "|" + Path.GetFileName(f))).ToArray();
                if (!Valid(output, key, manifest)) throw new InvalidDataException("Incomplete IL2CPP reference set.");
                var next = Path.Combine(stage, "manifest");
                File.WriteAllLines(next, manifest);
                var previous = Path.Combine(folder.FullName, "previous-" + Guid.NewGuid().ToString("N"));
                if (Directory.Exists(target)) Directory.Move(target, previous);
                try
                {
                    Directory.Move(output, target);
                    File.Move(next, cache, true);
                }
                catch
                {
                    if (Directory.Exists(target) && !Directory.Exists(output)) Directory.Move(target, output);
                    if (Directory.Exists(previous)) Directory.Move(previous, target);
                    throw;
                }
                Log("Local references generated successfully.");
            }
            finally
            {
                try { Directory.Delete(stage, true); }
                catch (Exception e) { Log("Temporary folder cleanup failed: " + e.Message); }
            }
            return 0;
        }
        catch (Exception e)
        {
            Log("Compatibility setup failed: " + e.Message);
            return 1;
        }
    }

    private static bool Valid(string path, string key, string[] lines)
    {
        if (lines.Length < 7 || lines[0] != key) return false;
        foreach (var name in new[] { "Il2CppDRS.Model.dll", "Il2CppDRS.Game.dll", "Il2CppDRS.Presentation.dll",
            "UnityEngine.CoreModule.dll", "Il2Cppmscorlib.dll", "MethodAddressToToken.db", "MethodXrefScanCache.db" })
            if (!File.Exists(Path.Combine(path, name))) return false;
        foreach (var line in lines.Skip(1))
        {
            var parts = line.Split('|');
            if (parts.Length != 2 || Path.GetFileName(parts[1]) != parts[1] || !long.TryParse(parts[0], out var size)) return false;
            var file = new FileInfo(Path.Combine(path, parts[1]));
            if (!file.Exists || file.Length != size || size == 0) return false;
        }
        return true;
    }

    private static string Hash(string file)
    {
        using var stream = File.OpenRead(file);
        using var sha = SHA256.Create();
        return Convert.ToHexString(sha.ComputeHash(stream));
    }

    private static void Execute(string workingDir, string program, params string[] args)
    {
        var start = new ProcessStartInfo(program) { WorkingDirectory = workingDir, UseShellExecute = false,
            CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var child = Process.Start(start) ?? throw new IOException("Cannot start " + program);
        var output = child.StandardOutput.ReadToEndAsync();
        var error = child.StandardError.ReadToEndAsync();
        child.WaitForExit();
        var details = error.GetAwaiter().GetResult() + output.GetAwaiter().GetResult();
        if (child.ExitCode != 0)
            throw new IOException(Path.GetFileName(program) + " failed. " + details[Math.Max(0, details.Length - 800)..]);
    }
}
