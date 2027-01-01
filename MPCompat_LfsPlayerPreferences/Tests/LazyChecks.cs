using System.IO.Compression;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using MPCompat_LfsPlayerPreferences;

internal static class LazyChecks
{
    private static readonly JsonSerializerOptions Fields = new() { IncludeFields = true };

    internal static void Run(Type gx, Action<bool, string> check)
    {
        const BindingFlags methods = BindingFlags.Static | BindingFlags.NonPublic;
        var exchange = gx.GetMethod("Exchange", methods, null,
            new[] { typeof(PlayerPreferenceStore), typeof(int), typeof(string), typeof(int), typeof(string) },
            null) ?? throw new MissingMethodException(gx.FullName, "Exchange");
        var decodeBar = gx.GetMethod("DecodeBar", methods) ?? throw new MissingMethodException(gx.FullName, "DecodeBar");
        var decodeIndex = gx.GetMethod("DecodeIndex", methods) ?? throw new MissingMethodException(gx.FullName, "DecodeIndex");

        void Verify(string legacy, bool full)
        {
            const int revision = 1033;
            const string partition = "colony:4";
            var store = new PlayerPreferenceStore(null!);
            store.Store(partition, "gizmos.v1", revision + ":" + legacy);
            using var document = Unpack(legacy);
            var json = document.RootElement;
            var enabled = json.GetProperty("Enabled").EnumerateArray()
                .Select(pawn => pawn.GetString()!).ToHashSet(StringComparer.Ordinal);
            var pawns = json.GetProperty("Pawns").EnumerateObject().ToArray();

            string Exchange(int colony, string id, int expected = -1, string payload = "") =>
                (string)exchange.Invoke(null, new object[] { store, colony, id, expected, payload })!;
            string Read(string id) => Exchange(4, id);
            string? Stored(string id) => store.Read(partition, "gizmos.v2." + id);

            void MatchBar(JsonElement expected, string record, bool? expectedEnabled, string label)
            {
                var decoded = (ITuple)decodeBar.Invoke(null, new object[] { Payload(record) })!;
                var bar = decoded[0]!;
                check(JsonElement.DeepEquals(expected, JsonSerializer.SerializeToElement(bar, bar.GetType(), Fields)), label);
                if (expectedEnabled.HasValue)
                    check((bool)decoded[1]! == expectedEnabled.Value, "retains custom bar enabled state");
            }

            check(Exchange(5, "default") == "0:" && Stored("default") == null,
                "another colony cannot read or migrate the legacy layout");
            var single = Read("default");
            var multi = Read("multi");
            var index = Read("index");
            check(new[] { single, multi, index }.All(record => record.StartsWith(revision + ":", StringComparison.Ordinal)),
                "split records inherit the legacy revision");
            MatchBar(json.GetProperty("Single"), single, null, "split default matches all original fields");
            MatchBar(json.GetProperty("Multi"), multi, null, "split multi matches all original fields");
            var listed = (SortedDictionary<string, bool>)decodeIndex.Invoke(null, new object[] { Payload(index) })!;
            check(listed.Count == pawns.Length &&
                pawns.All(pawn => listed.TryGetValue(pawn.Name, out var on) && on == enabled.Contains(pawn.Name)),
                "split index retains every pawn and its enabled state");

            var originalPawns = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var pawn in pawns)
            {
                var id = "pawn." + pawn.Name;
                var record = Read(id);
                check(record.StartsWith(revision + ":", StringComparison.Ordinal), "custom bar inherits the legacy revision");
                MatchBar(pawn.Value, record, enabled.Contains(pawn.Name), "split custom bar matches all original fields");
                originalPawns.Add(id, record);
            }
            if (full)
                check(pawns.Length == 4 && enabled.Count == 0, "full fixture contains four inactive custom bars");

            var updated = Exchange(4, "default", revision, Payload(multi));
            check(updated == (revision + 1) + ":" + Payload(multi) && Stored("default") == updated,
                "default edit commits its own revision");
            check(Exchange(4, "default", revision, Payload(single)) == updated,
                "stale default edit cannot replace the new revision");
            check(Read("multi") == multi && Read("index") == index && originalPawns.All(pair => Read(pair.Key) == pair.Value),
                "default edit leaves multi, index and custom records intact");

            try
            {
                Exchange(4, "default", revision + 1, "not base64");
                check(false, "reject malformed layout");
            }
            catch (TargetInvocationException error) when (error.InnerException is FormatException or InvalidDataException)
            {
                check(Read("default") == updated, "malformed edit leaves stored layout intact");
            }

            var multiUpdate = Exchange(4, "multi", revision, Payload(single));
            check(multiUpdate == (revision + 1) + ":" + Payload(single) && Read("default") == updated,
                "multi edit succeeds against its independent revision");
            check(Exchange(5, "default") == "0:" && Exchange(5, "multi") == "0:",
                "writes remain isolated to the selected colony");
            if(full)
            {
                var spellBar=((ITuple)decodeBar.Invoke(null,new object[]{Payload(single)})!)[0]!;
                var encode=gx.GetMethod("EncodeBar",methods)!;
                string pawnCopy=(string)encode.Invoke(null,new object[]{spellBar,true})!;
                string normal=Payload(single);
                var three=new[]{Exchange(7,"default",0,normal),Exchange(7,"multi",0,normal),
                    Exchange(7,"pawn.Human007",0,pawnCopy)};
                check(three.All(r=>r.StartsWith("1:") && r.Length<=PreferenceCodec.Limit &&
                      PreferenceCodec.Unpack(PreferenceCodec.Pack(r))==r),"three full templates fit independently");
                MatchBar(json.GetProperty("Single"),three[2],true,"full template loads as active custom pawn bar");
                Exchange(7,"default",1,Payload(multi));
                check(Exchange(7,"multi")==three[1] && Exchange(7,"pawn.Human007")==three[2],
                    "editing default leaves identical template copies intact");
                Console.WriteLine("Template bytes including revisions: "+string.Join(", ",three.Select(r=>r.Length))+
                    ", combined "+three.Sum(r=>r.Length)+", index "+Exchange(7,"index").Length);
            }
        }

        Verify(SyntheticLegacy(), false);
        var fullPath = Environment.GetEnvironmentVariable("RW_MAGE_V1");
        if (!string.IsNullOrWhiteSpace(fullPath))
            Verify(File.ReadAllText(fullPath).Trim(), true);
    }

    private static string Payload(string record) => record[(record.IndexOf(':') + 1)..];

    private static JsonDocument Unpack(string payload)
    {
        using var buffer = new MemoryStream(Convert.FromBase64String(payload));
        using var decoder = new DeflateStream(buffer, CompressionMode.Decompress);
        return JsonDocument.Parse(decoder);
    }

    private static string SyntheticLegacy()
    {
        object Bar(string name, string key) => new
        {
            nextFolder = 2,
            hiddenKeys = new[] { "Attack" },
            hiddenLabels = new[] { "Attack" },
            gizmoOrder = new[] { "Folder_1", key },
            folders = new[]
            {
                new
                {
                    id = "Folder_1",
                    name,
                    icon = "",
                    color = "",
                    parent = "",
                    noName = false,
                    colorIcon = false,
                    cluster = false,
                    recent = false,
                    open = true,
                    hidden = false,
                    shows = 0,
                    keys = new[] { key },
                    labels = new[] { name },
                    copies = Array.Empty<string>(),
                    copyLabels = Array.Empty<string>()
                }
            }
        };
        var data = new
        {
            Single = Bar("École 🪄", "Mana:Fire"),
            Multi = Bar("Group", "Mana:Water"),
            Pawns = new Dictionary<string, object>
            {
                ["Human123"] = Bar("Custom", "Mana:Air"),
                ["Human124"] = Bar("Inactive", "Mana:Earth")
            },
            Enabled = new[] { "Human123" }
        };
        using var buffer = new MemoryStream();
        using (var encoder = new DeflateStream(buffer, CompressionLevel.Fastest, true))
            JsonSerializer.Serialize(encoder, data);
        return Convert.ToBase64String(buffer.ToArray());
    }
}
