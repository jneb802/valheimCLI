using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEngine;

namespace valheimCLI;

/// <summary>
/// Read-only inspection of PraetorisClient's island API (PraetorisClient.Islands.IslandApi), for map images and
/// server/client comparison. Works in a client console and through the CLI socket on a dedicated server.
/// </summary>
internal static class IslandInspectionCommands
{
    private const string ApiType = "PraetorisClient.Islands.IslandApi";
    /// <summary>MWL's port trader prefabs (the Port component's object).</summary>
    private static readonly HashSet<int> PortTraderHashes = new HashSet<int> { "PortTrader".GetStableHashCode(), "MWL_PortTrader".GetStableHashCode() };

    internal static void Register()
    {
        new Terminal.ConsoleCommand("cli_islands", "List PraetorisClient islands and MWL ports, or write a map dump: cli_islands [dump <folder> [pixels=1024]]",
            args => Run(args.Args, args.Context.AddString), isCheat: true);
        new Terminal.ConsoleCommand("cli_island_at", "PraetorisClient island and port place name at a point: cli_island_at <x> <z>",
            args => Run(args.Args, args.Context.AddString), isCheat: true);
    }

    /// <summary>The CLI socket path, so a dedicated server (no console) can answer too.</summary>
    internal static bool TryExecute(string command, Action<string> output)
    {
        string[] args = command.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        if (args.Length == 0 || (args[0] != "cli_islands" && args[0] != "cli_island_at")) return false;
        Run(args, output);
        return true;
    }

    private static void Run(string[] args, Action<string> output)
    {
        Type? api = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(ApiType, false)).FirstOrDefault(t => t != null);
        if (api == null) { output("ERROR: PraetorisClient island API is absent"); return; }
        if (WorldGenerator.instance == null) { output("ERROR: No world is loaded"); return; }

        if (args[0] == "cli_island_at")
        {
            if (args.Length < 3 || !float.TryParse(args[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float x) ||
                !float.TryParse(args[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float z))
            { output("ERROR: cli_island_at <x> <z>"); return; }
            Vector3 point = new Vector3(x, 0f, z);
            object[] island = { point, -1, "" };
            bool found = (bool)api.GetMethod("TryGetIsland")!.Invoke(null, island);
            object[] place = { point, 1024f, "" };
            bool named = (bool)api.GetMethod("TryGetPlaceName")!.Invoke(null, place);
            output("found=" + found + " id=" + island[1] + " island=" + island[2] + " place=" + (named ? place[2] : ""));
            return;
        }

        IList islands = (IList)api.GetMethod("GetIslands")!.Invoke(null, null);
        List<string> lines = new List<string>();
        foreach (object island in islands)
        {
            Type type = island.GetType();
            lines.Add("island=" + type.GetProperty("Id")!.GetValue(island) + " name=" + type.GetProperty("Name")!.GetValue(island) +
                      " center=" + F(type.GetProperty("CenterX")!.GetValue(island)) + "," + F(type.GetProperty("CenterZ")!.GetValue(island)) +
                      " cells=" + type.GetProperty("CellCount")!.GetValue(island));
        }

        List<(Vector3 Position, string Name, string Place)> ports = Ports(api);
        output("seed=" + WorldGenerator.instance.m_world.m_seed + " islands=" + islands.Count + " ports=" + ports.Count +
               " server=" + (ZNet.instance != null && ZNet.instance.IsServer()));
        foreach ((Vector3 Position, string Name, string Place) port in ports)
            output("port=" + port.Name + " position=" + F(port.Position.x) + "," + F(port.Position.z) + " place=" + port.Place);

        if (args.Length >= 3 && args[1] == "dump")
        {
            int pixels = args.Length > 3 && int.TryParse(args[3], out int n) ? Mathf.Clamp(n, 64, 4096) : 1024;
            Dump(api, args[2], pixels, lines, ports, output);
            return;
        }

        foreach (string line in lines.Take(200)) output(line);
    }

    /// <summary>
    /// Writes islands.json (islands and ports) and islands.bin: per pixel, from x = -10500 and z = +10500 (top left), one
    /// byte of biome (log2 of Heightmap.Biome + 1, 0 = none) and a little-endian int16 island id (-1 = water).
    /// </summary>
    private static void Dump(Type api, string folder, int pixels, List<string> islands, List<(Vector3 Position, string Name, string Place)> ports, Action<string> output)
    {
        Directory.CreateDirectory(folder);
        MethodInfo idAt = api.GetMethod("GetIslandIdAt")!;
        float size = 21000f / pixels;
        byte[] data = new byte[pixels * pixels * 3];
        System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        for (int row = 0; row < pixels; row++)
        {
            float z = 10500f - (row + 0.5f) * size;
            for (int column = 0; column < pixels; column++)
            {
                float x = -10500f + (column + 0.5f) * size;
                int offset = (row * pixels + column) * 3;
                Heightmap.Biome biome = WorldGenerator.instance.GetBiome(x, z);
                data[offset] = (byte)(biome == Heightmap.Biome.None ? 0 : Mathf.RoundToInt(Mathf.Log((int)biome, 2)) + 1);
                short id = (short)(int)idAt.Invoke(null, new object[] { new Vector3(x, 0f, z) });
                data[offset + 1] = (byte)(id & 0xff);
                data[offset + 2] = (byte)((id >> 8) & 0xff);
            }
        }

        File.WriteAllBytes(Path.Combine(folder, "islands.bin"), data);
        StringBuilder json = new StringBuilder();
        json.Append("{\"seed\":").Append(WorldGenerator.instance.m_world.m_seed).Append(",\"world\":\"").Append(Escape(ZNet.World?.m_name ?? ""))
            .Append("\",\"pixels\":").Append(pixels).Append(",\"server\":").Append(ZNet.instance != null && ZNet.instance.IsServer() ? "true" : "false")
            .Append(",\"islands\":[");
        IList list = (IList)api.GetMethod("GetIslands")!.Invoke(null, null);
        for (int i = 0; i < list.Count; i++)
        {
            object island = list[i];
            Type type = island.GetType();
            if (i > 0) json.Append(',');
            json.Append("{\"id\":").Append(type.GetProperty("Id")!.GetValue(island))
                .Append(",\"name\":\"").Append(Escape((string)type.GetProperty("Name")!.GetValue(island))).Append('"')
                .Append(",\"x\":").Append(F(type.GetProperty("CenterX")!.GetValue(island)))
                .Append(",\"z\":").Append(F(type.GetProperty("CenterZ")!.GetValue(island)))
                .Append(",\"cells\":").Append(type.GetProperty("CellCount")!.GetValue(island)).Append('}');
        }

        json.Append("],\"ports\":[");
        for (int i = 0; i < ports.Count; i++)
        {
            if (i > 0) json.Append(',');
            json.Append("{\"name\":\"").Append(Escape(ports[i].Name)).Append("\",\"place\":\"").Append(Escape(ports[i].Place))
                .Append("\",\"x\":").Append(F(ports[i].Position.x)).Append(",\"z\":").Append(F(ports[i].Position.z)).Append('}');
        }

        json.Append("]}");
        File.WriteAllText(Path.Combine(folder, "islands.json"), json.ToString());
        output("OK: wrote " + folder + " (" + pixels + "x" + pixels + ", " + list.Count + " islands, " + ports.Count + " ports) in " + clock.ElapsedMilliseconds + " ms");
    }

    /// <summary>
    /// MWL ports: the server reads every port trader ZDO (its stored PortName) and every port location that has no
    /// trader yet; a client reads the trader ZDOs it has. Place is the name the island API gives for the position.
    /// </summary>
    private static List<(Vector3 Position, string Name, string Place)> Ports(Type api)
    {
        List<(Vector3 Position, string Name, string Place)> ports = new List<(Vector3 Position, string Name, string Place)>();
        MethodInfo placeName = api.GetMethod("TryGetPlaceName")!;
        string Place(Vector3 position)
        {
            object[] call = { position, 1024f, "" };
            return (bool)placeName.Invoke(null, call) ? (string)call[2] : "";
        }

        if (ZDOMan.instance != null)
        {
            foreach (ZDO zdo in ZDOMan.instance.m_objectsByID.Values)
            {
                if (!PortTraderHashes.Contains(zdo.GetPrefab())) continue;
                ports.Add((zdo.GetPosition(), zdo.GetString("PortName"), Place(zdo.GetPosition())));
            }
        }

        if (ZoneSystem.instance != null && ZNet.instance != null && ZNet.instance.IsServer())
        {
            foreach (ZoneSystem.LocationInstance location in ZoneSystem.instance.GetLocationList())
            {
                if (location.m_location?.m_group != "MWL_Ports") continue;
                if (ports.Any(p => (p.Position - location.m_position).sqrMagnitude < 50f * 50f)) continue;
                ports.Add((location.m_position, "(not visited)", Place(location.m_position)));
            }
        }

        ports.Sort((a, b) => a.Position.x != b.Position.x ? a.Position.x.CompareTo(b.Position.x) : a.Position.z.CompareTo(b.Position.z));
        return ports;
    }

    private static string F(object value) => Convert.ToSingle(value, CultureInfo.InvariantCulture).ToString("F0", CultureInfo.InvariantCulture);

    private static string Escape(string text) => text.Replace("\\", "\\\\").Replace("\"", "\\\"");
}
