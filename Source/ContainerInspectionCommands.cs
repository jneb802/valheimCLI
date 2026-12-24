using System;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using UnityEngine;

namespace valheimCLI;

/// <summary>Read-only container persistence checks. These commands do not open, lock or change a container.</summary>
internal static class ContainerInspectionCommands
{
    internal static void Register()
    {
        new Terminal.ConsoleCommand("cli_container_tables", "List chest tables: <location prefix or prefab> [container prefix|*] [rolls per table]", args =>
            InspectTables(args.Args, args.Context.AddString), isCheat: true);

        new Terminal.ConsoleCommand("cli_container_fingerprint", "Compare a nearby container's saved item bytes with a fresh save of its loaded inventory: cli_container_fingerprint [radius=5]", args =>
        {
            float radius = 5f;
            if (args.Length > 1 && (!float.TryParse(args[1], NumberStyles.Float, CultureInfo.InvariantCulture, out radius) || radius <= 0 || radius > 50))
            { args.Context.AddString("ERROR: cli_container_fingerprint [radius 0-50]"); return; }
            Player player = Player.m_localPlayer;
            if (player == null) { args.Context.AddString("ERROR: No local player"); return; }
            Container? container = UnityEngine.Object.FindObjectsByType<Container>(FindObjectsSortMode.None)
                .Where(item => Vector3.Distance(item.transform.position, player.transform.position) <= radius)
                .OrderBy(item => Vector3.Distance(item.transform.position, player.transform.position)).FirstOrDefault();
            ZNetView? view = container != null ? container.GetComponent<ZNetView>() : null;
            if (container == null || view == null || !view.IsValid()) { args.Context.AddString("ERROR: No networked container within " + radius + " m"); return; }
            ZDO zdo = view.GetZDO();
            byte[] saved = zdo.GetByteArray(ZDOVars.s_items) ?? Array.Empty<byte>();
            ZPackage package = new ZPackage();
            container.GetInventory().Save(package);
            byte[] fresh = package.GetArray();
            string Hash(byte[] bytes) { using SHA256 sha = SHA256.Create(); return Convert.ToBase64String(sha.ComputeHash(bytes)); }
            string Version(byte[] bytes) => bytes.Length >= 4 ? BitConverter.ToInt32(bytes, 0).ToString(CultureInfo.InvariantCulture) : "none";
            args.Context.AddString($"container={container.name} zdo={zdo.m_uid} owner={zdo.GetOwner()} localIsOwner={view.IsOwner()} inUse={container.IsInUse()} items={container.GetInventory().NrOfItems()} size={container.GetInventory().GetWidth()}x{container.GetInventory().GetHeight()}");
            args.Context.AddString($"saved bytes={saved.Length} version={Version(saved)} sha256={Hash(saved)}");
            args.Context.AddString($"fresh bytes={fresh.Length} version={Version(fresh)} sha256={Hash(fresh)} matches={saved.SequenceEqual(fresh)}");
            foreach (ItemDrop.ItemData item in container.GetInventory().GetAllItems())
                args.Context.AddString($"item={item.m_dropPrefab?.name ?? item.m_shared.m_name} stack={item.m_stack} grid={item.m_gridPos.x},{item.m_gridPos.y} customKeys={item.m_customData.Count}");
        }, isCheat: true);
    }

    internal static void InspectTables(string[] args, Action<string> output)
    {
        int rolls = 0;
        if (args.Length < 2 || (args.Length > 3 && (!int.TryParse(args[3], out rolls) || rolls < 0 || rolls > 100000)))
        {
            output("ERROR: cli_container_tables <location prefix or prefab> [container prefix|*] [0-100000]");
            return;
        }
        ZoneSystem zones = ZoneSystem.instance;
        if (!zones || !Game.instance || !ZNetScene.instance) { output("ERROR: Load a world first"); return; }
        bool Matches(string name, string prefix) => prefix == "*" || name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        int remaining = 200000;
        void Inspect(GameObject root, string label)
        {
            foreach (Container chest in root.GetComponentsInChildren<Container>(true))
            {
                if (args.Length > 2 && !Matches(chest.name, args[2])) continue;
                DropTable table = chest.m_defaultItems;
                string items = string.Join(",", table.m_drops.Select(d => FormattableString.Invariant($"{d.m_item?.name}:{d.m_stackMin}-{d.m_stackMax}@{d.m_weight}/{d.m_dontScale}")));
                RandomSpawn spawn = chest.GetComponent<RandomSpawn>();
                float chance = spawn ? spawn.m_chanceToSpawn : 100f;
                output(FormattableString.Invariant($"{label} spawnPct={chance} chest={chest.name} range={table.m_dropMin}-{table.m_dropMax} chance={table.m_dropChance} unique={table.m_oneOfEach} items={items}"));
                if (rolls == 0) continue;
                if (remaining < rolls) { output("ERROR: roll limit reached"); return; }
                remaining -= rolls;
                Sample(table, rolls, output);
            }
        }
        GameObject prefab = ZNetScene.instance.GetPrefab(args[1]);
        if (prefab) { Inspect(prefab, "prefab=" + args[1]); return; }
        ZoneSystem.ZoneLocation[] matches = zones.m_locations.Where(location =>
            location.m_enable && location.m_prefab.IsValid && Matches(location.m_prefab.name, args[1])).ToArray();
        // Loading every location on the game thread can stall world generation for minutes.
        if (matches.Length > 16) { output("ERROR: Use a narrower prefix (16 locations maximum)"); return; }
        foreach (ZoneSystem.ZoneLocation location in matches)
        {
            location.m_prefab.Load();
            try
            {
                int count = zones.m_locationInstances.Values.Count(instance => instance.m_location == location);
                if (location.m_prefab.Asset)
                    Inspect(location.m_prefab.Asset, $"location={location.m_prefab.name} biome={location.m_biome} count={count} target={location.m_quantity}");
            }
            finally { location.m_prefab.Release(); }
        }
    }

    private static void Sample(DropTable table, int rolls, Action<string> output)
    {
        UnityEngine.Random.State state = UnityEngine.Random.state;
        try
        {
            UnityEngine.Random.InitState(224);
            System.Collections.Generic.Dictionary<string, int> hits = new();
            System.Collections.Generic.HashSet<string> seen = new();
            for (int i = 0; i < rolls; i++)
            {
                seen.Clear();
                foreach (ItemDrop.ItemData item in table.GetDropListItems())
                {
                    string name = item.m_dropPrefab.name;
                    if (!seen.Add(name)) continue;
                    hits.TryGetValue(name, out int previous);
                    hits[name] = previous + 1;
                }
            }
            output($"rolls={rolls} chestsWithItem=" + string.Join(",", hits.Select(pair => $"{pair.Key}:{pair.Value}")));
        }
        finally { UnityEngine.Random.state = state; }
    }
}
