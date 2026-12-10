using System.Buffers.Binary;
using Il2CppDRS.Model;
using System.Security.Cryptography;
using System.Text.Json;
using System.IO.Compression;

namespace DarkestDaysTweaks;

// Only immutable observations. A shared seed or cycle does not prove ancestry.
internal sealed class SaveHistory
{
    internal sealed record Source(string File, long WrittenUtc);
    internal sealed record Snapshot(string Hash, string Seed, string Pair, int Version, int Day, int Cycle,
        int Phase, string CycleId, string PhaseId, string Difficulty, Source[] Sources,
        Dictionary<string,string> Areas);
    private readonly string root;
    private readonly Dictionary<string,(long,long)> known = new();
    private readonly Queue<(string File,string Source)> pending = new();
    private readonly HashSet<string> queued = new();
    private Dictionary<string,string>? names;
    private readonly Action<string> report;

    internal SaveHistory(string directory, Action<string> report)
    {
        root = Path.Combine(directory,"DarkestDaysTweaks.History","v1");
        this.report = report;
    }

    internal void Scan(string folder, string kind, bool archive = false)
    {
        if (!Directory.Exists(folder)) return;
        foreach (var file in Directory.EnumerateFiles(folder,archive ? "*.sav" : "gamesave_*.sav*",
            archive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly))
        {
            if (!file.EndsWith(".sav",StringComparison.OrdinalIgnoreCase) &&
                !file.EndsWith(".sav.bak",StringComparison.OrdinalIgnoreCase)) continue;
            var f = new FileInfo(file);
            if (!f.Exists || known.GetValueOrDefault(file)==(f.LastWriteTimeUtc.Ticks,f.Length)) continue;
            if (queued.Add(file)) pending.Enqueue((file,kind+"/"+Path.GetRelativePath(folder,file)));
        }
    }

    internal void Tick()
    {
        if (pending.Count==0) return;
        names ??= ZombieHistory.Definitions();
        var (file,source)=pending.Dequeue();
        queued.Remove(file);
        var info=new FileInfo(file);
        if (!info.Exists) return;
        var stamp=(info.LastWriteTimeUtc.Ticks,info.Length);
        if (stamp.Length is <=0 or >67108864) return;
        var bytes=File.ReadAllBytes(file);
        info.Refresh();
        if (!info.Exists || stamp!=(info.LastWriteTimeUtc.Ticks,info.Length) || bytes.Length!=stamp.Length) return;
        try
        {
            Observe(bytes,new(source,stamp.Ticks));
            known[file]=stamp;
        }
        catch (InvalidDataException e) { report($"Skipped {source}: {e.Message}"); known[file]=stamp; }
    }

    internal static void Validate(ReadOnlySpan<byte> data)
    {
        var ids = new HashSet<uint>();
        while (!data.IsEmpty)
        {
            if (data.Length<41 || data[4]!=32 || !ids.Add(BinaryPrimitives.ReadUInt32LittleEndian(data)))
                throw new InvalidDataException("Invalid KVS header");
            int count=BinaryPrimitives.ReadInt32LittleEndian(data[37..]);
            if (count<0 || count>data.Length-41 ||
                !Convert.ToHexString(MD5.HashData(data.Slice(41,count))).Equals(
                    System.Text.Encoding.ASCII.GetString(data.Slice(5,32)),StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Invalid KVS length or checksum");
            data=data[(41+count)..];
        }
        if (!ids.Contains(65536) || !ids.Contains(131072)) throw new InvalidDataException("Missing game chunks");
    }

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    private string AreaPath(string id) => Path.Combine(root,"areas",id+".gz");
    private string IndexPath(string hash) => Path.Combine(root,"snapshots",hash+".json");
    internal Snapshot Read(string hash) => JsonSerializer.Deserialize<Snapshot>(File.ReadAllBytes(IndexPath(hash)))
        ?? throw new InvalidDataException("Empty snapshot");
    internal ZombieHistory.Area Area(string id)
    {
        using var stream=File.OpenRead(AreaPath(id));
        using var gzip=new GZipStream(stream,CompressionMode.Decompress);
        using var buffer=new MemoryStream();
        gzip.CopyTo(buffer);
        var bytes=buffer.ToArray();
        if (Hash(bytes)!=id) throw new InvalidDataException("Damaged location history");
        return JsonSerializer.Deserialize<ZombieHistory.Area>(bytes) ?? throw new InvalidDataException("Empty area");
    }

    private void Observe(byte[] bytes,Source source)
    {
        string hash=Hash(bytes);
        string path=IndexPath(hash);
        if (File.Exists(path))
        {
            var old=Read(hash);
            if (!old.Sources.Contains(source))
                PhaseBackupFiles.WriteAtomic(path,JsonSerializer.SerializeToUtf8Bytes(old with {Sources=old.Sources.Append(source).ToArray()}));
            return;
        }
        Validate(bytes);
        var model=SaveBackups.ReadCompatibleModel(bytes,out var meta);
        if (model?.GameCycle is not { } c || meta==null || c.DaysPassed!=meta.DaysPassed ||
            c.CurrentCycleGuid.ToString()!=meta.GameCycle.ToString()) throw new InvalidDataException("Incompatible model or metadata");
        var areas=new Dictionary<string,string>();
        foreach (var (key,area) in ZombieHistory.Extract(model,names!))
        {
            var raw=JsonSerializer.SerializeToUtf8Bytes(area);
            var id=Hash(raw);
            if (!File.Exists(AreaPath(id)))
            {
                using var buffer=new MemoryStream();
                using (var gzip=new GZipStream(buffer,CompressionLevel.Fastest,true)) gzip.Write(raw);
                PhaseBackupFiles.WriteAtomic(AreaPath(id),buffer.ToArray());
            }
            areas[key]=id;
        }
        var snapshot=new Snapshot(hash,model.RandomSeed.ToString("X8"),meta.StartingSurvivorPairID.ToString(),
            meta.ModelVersionNumber,c.DaysPassed,c.CyclesPassed,c.CurrentPhaseIndex,c.CurrentCycleGuid.ToString(),
            c.CurrentPhaseGuid.ToString(),meta.DifficultySettingPresetType,new[]{source},areas);
        PhaseBackupFiles.WriteAtomic(path,JsonSerializer.SerializeToUtf8Bytes(snapshot));
    }

    internal ZombieHistory.Live? FindOriginal(GameModel model, GameModelMeta meta,
        Il2CppDRS.SerializableGuid.SerializableGuid location,
        Il2CppDRS.Model.Location.NpcSpawning.NpcSpawnLayoutModel layout,
        Il2CppDRS.Model.Location.NpcSpawning.NpcSpawnModel spawn)
    {
        if (!Directory.Exists(Path.Combine(root,"snapshots"))) return null;
        var cycle=model.GameCycle;
        if (meta==null || cycle==null) return null;
        var key=location.ToString();
        var id=spawn.NpcGuid.ToString();
        var current=new Snapshot("",model.RandomSeed.ToString("X8"),meta.StartingSurvivorPairID.ToString(),
            meta.ModelVersionNumber,cycle.DaysPassed,cycle.CyclesPassed,cycle.CurrentPhaseIndex,
            cycle.CurrentCycleGuid.ToString(),cycle.CurrentPhaseGuid.ToString(),meta.DifficultySettingPresetType,
            Array.Empty<Source>(),new());
        var p=spawn.SpawnPosition;
        var q=spawn.SpawnRotation;
        var layouts=layout.PopulatedLayouts.ToArray().Select(x=>x.ToString()).ToArray();
        ZombieHistory.Live? result=null;
        foreach (var state in Campaign(current))
        {
            if (state.Cycle>=current.Cycle || !state.Areas.TryGetValue(key,out var areaId)) continue;
            var area=Area(areaId);
            if (!area.Main(id) || area.Dead.Contains(id) || !area.Layouts.SequenceEqual(layouts)) continue;
            var old=area.Spawns.Single(s=>s.Id==id);
            if (old.Alertness || old.Global || old.Conversation || old.Type!=spawn.NpcTypeConfigGuid.ToString() ||
                old.Visual!=spawn.VisualGuid.ToString() || !old.Position.SequenceEqual(new[]{p.x,p.y,p.z}) ||
                !old.Rotation.SequenceEqual(new[]{q.x,q.y,q.z,q.w})) continue;
            var live=area.Alive.SingleOrDefault(n=>n.Id==id && !n.Human && n.Health>0);
            if (live==null) continue;
            if (live.Sequence!=new string('0',32) || live.Trust!=0 || live.MaxHealth<=0) return null;
            if (result!=null && (result.Discovery!=live.Discovery || result.MaxHealth!=live.MaxHealth ||
                result.Capacity!=live.Capacity || result.Trust!=live.Trust)) return null;
            result=live;
        }
        return result;
    }

    // Candidates only. Distinct saves in the same cycle may be different branches.
    internal IEnumerable<(Snapshot State,ZombieHistory.Live Model)> EarlierModels(
        Snapshot current,string location,string id)
    {
        if (!current.Areas.TryGetValue(location,out var areaId)) yield break;
        var now=Area(areaId);
        if (!now.Main(id) || !now.Dead.Contains(id) || now.Alive.Any(n=>n.Id==id)) yield break;
        var target=now.Spawns.Single(s=>s.Id==id);
        if (target.Global || target.Conversation || target.Name is not
            ("ZombieThreat_Static" or "ZombieThreat_Static_Random_Turn" or "ZombieThreat_Patrol" or
             "ZombieThreat_Patrol_Random_Turn" or "ZombieThreat_Dormant_1s" or "ZombieThreat_Dormant_3s")) yield break;
        foreach (var state in Campaign(current))
        {
            if (state.Cycle>=current.Cycle || !state.Areas.TryGetValue(location,out var key)) continue;
            var old=Area(key);
            if (!old.Main(id) || old.Dead.Contains(id) || !old.Layouts.SequenceEqual(now.Layouts)) continue;
            var spawn=old.Spawns.Single(s=>s.Id==id);
            if (spawn.Global || spawn.Conversation || spawn.Type!=target.Type || spawn.Visual!=target.Visual ||
                !spawn.Position.SequenceEqual(target.Position) || !spawn.Rotation.SequenceEqual(target.Rotation)) continue;
            var matches=old.Alive.Where(n=>n.Id==id && !n.Human && n.Health>0).ToArray();
            if (matches.Length==1) yield return (state,matches[0]);
        }
    }

    internal IEnumerable<Snapshot> Campaign(Snapshot current) =>
        Directory.EnumerateFiles(Path.Combine(root,"snapshots"),"*.json")
            .Select(path=>Read(Path.GetFileNameWithoutExtension(path)))
            .Where(s=>s.Seed==current.Seed && s.Pair==current.Pair && s.Version==current.Version &&
                s.Difficulty==current.Difficulty && s.Cycle<=current.Cycle)
            .OrderBy(s=>s.Cycle).ThenBy(s=>s.Phase).ThenBy(s=>s.Hash);
}
