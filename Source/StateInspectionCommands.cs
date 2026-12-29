using System;
using System.Globalization;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace valheimCLI;

internal static class StateInspectionCommands
{
    // The server destroys a ZDO whose prefab is missing when its zone loads (ZNetScene.CreateObjects).
    // Keep its prefab and position so cli_missing_prefabs still counts it after the area was visited.
    private static readonly Dictionary<ZDOID, (int Prefab, Vector3 Position)> DestroyedMissing = new();

    [HarmonyPatch(typeof(ZNetScene), "CreateObject")]
    private static class RecordMissingPrefab
    {
        private static void Postfix(ZDO zdo, GameObject __result)
        {
            int prefab = zdo.GetPrefab();
            if (__result == null && prefab != 0 && ZNet.instance != null && ZNet.instance.IsServer() && !ZNetScene.instance.HasPrefab(prefab))
                DestroyedMissing[zdo.m_uid] = (prefab, zdo.GetPosition());
        }
    }

    [HarmonyPatch(typeof(ZNet), "Shutdown")]
    private static class ClearMissingPrefabs
    {
        private static void Postfix() => DestroyedMissing.Clear();
    }

    internal static void Register()
    {
        new Terminal.ConsoleCommand("cli_world_prefabs", "Read known saved objects by exact prefab and an optional string metadata key: <prefab> [metadata-key]", args =>
        {
            if (args.Length < 2 || ZDOMan.instance == null) { args.Context.AddString("ERROR: Join a world and specify a prefab"); return; }
            int hash = args[1].GetStableHashCode();
            ZDO[] records = ZDOMan.instance.m_objectsByID.Values.Where(data => data.GetPrefab() == hash)
                .OrderBy(data => data.GetPosition().x).ThenBy(data => data.GetPosition().z).ToArray();
            args.Context.AddString("scope=" + (ZNet.instance.IsServer() ? "server-world" : "client-known") + " matched=" + records.Length + " shown=" + Math.Min(100, records.Length));
            foreach (ZDO data in records.Take(100))
                args.Context.AddString("id=" + data.m_uid + " position=" + data.GetPosition().ToString("F3") +
                    (args.Length > 2 ? " " + args[2] + "=" + data.GetString(args[2]) : ""));
        }, isCheat: true);
        new Terminal.ConsoleCommand("cli_live_scale", "Compare the size of loaded network objects with their saved size: cli_live_scale <prefab-text> [radius=100]. Matches prefab names that contain the text.", args =>
        {
            if (Player.m_localPlayer == null || ZNetScene.instance == null) { args.Context.AddString("ERROR: No local player"); return; }
            float radius = 100f;
            if (args.Length < 2 || args.Length > 3 || (args.Length == 3 && (!float.TryParse(args[2], NumberStyles.Float, CultureInfo.InvariantCulture, out radius) || float.IsNaN(radius) || radius <= 0f)))
            { args.Context.AddString("ERROR: Usage: cli_live_scale <prefab-text> [radius]"); return; }
            Vector3 center = Player.m_localPlayer.transform.position;
            ZNetView[] views = ZNetScene.instance.m_instances.Values
                .Where(view => view != null && view.IsValid() && view.GetPrefabName().IndexOf(args[1], StringComparison.OrdinalIgnoreCase) >= 0 &&
                    Vector3.Distance(view.transform.position, center) <= radius)
                .OrderBy(view => view.GetPrefabName()).ThenBy(view => view.transform.position.x).ThenBy(view => view.transform.position.z).ToArray();
            args.Context.AddString("LIVE_SCALE matched=" + views.Length + " radius=" + radius.ToString(CultureInfo.InvariantCulture));
            foreach (ZNetView view in views)
            {
                ZDO data = view.GetZDO();
                string saved = data.GetVec3(ZDOVars.s_scaleHash, out Vector3 vector) ? vector.ToString("F3")
                    : data.GetFloat(ZDOVars.s_scaleScalarHash, out float scalar) ? scalar.ToString("F3", CultureInfo.InvariantCulture) : "none";
                args.Context.AddString("prefab=" + view.GetPrefabName() + " id=" + data.m_uid + " position=" + view.transform.position.ToString("F3") +
                    " live=" + view.transform.localScale.ToString("F3") + " saved=" + saved);
            }
        }, isCheat: true);
        new Terminal.ConsoleCommand("cli_missing_prefabs", "Count saved objects whose prefab is not registered in ZNetScene (missing mod content): [x z radius]. Includes objects the server already destroyed when their zone loaded. Without a position it checks the whole world.", args =>
        {
            if (ZDOMan.instance == null || ZNetScene.instance == null) { args.Context.AddString("ERROR: Join a world first"); return; }
            bool area = args.Length >= 4;
            float centerX = 0f, centerZ = 0f, radius = 0f;
            if (area && (!float.TryParse(args[1], NumberStyles.Float, CultureInfo.InvariantCulture, out centerX) ||
                         !float.TryParse(args[2], NumberStyles.Float, CultureInfo.InvariantCulture, out centerZ) ||
                         !float.TryParse(args[3], NumberStyles.Float, CultureInfo.InvariantCulture, out radius)))
            { args.Context.AddString("ERROR: Usage: cli_missing_prefabs [x z radius]"); return; }
            int checkedCount = 0;
            System.Collections.Generic.Dictionary<int, int> missing = new System.Collections.Generic.Dictionary<int, int>();
            bool Inside(Vector3 position)
            {
                float dx = position.x - centerX, dz = position.z - centerZ;
                return !area || dx * dx + dz * dz <= radius * radius;
            }
            foreach (ZDO data in ZDOMan.instance.m_objectsByID.Values)
            {
                if (!Inside(data.GetPosition())) continue;
                checkedCount++;
                int prefab = data.GetPrefab();
                if (!ZNetScene.instance.HasPrefab(prefab))
                    missing[prefab] = missing.TryGetValue(prefab, out int count) ? count + 1 : 1;
            }
            int destroyed = 0;
            foreach (KeyValuePair<ZDOID, (int Prefab, Vector3 Position)> entry in DestroyedMissing)
            {
                if (ZDOMan.instance.m_objectsByID.ContainsKey(entry.Key) || !Inside(entry.Value.Position)) continue;
                destroyed++;
                missing[entry.Value.Prefab] = missing.TryGetValue(entry.Value.Prefab, out int count) ? count + 1 : 1;
            }
            args.Context.AddString("MISSING_PREFABS scope=" + (area ? "area" : "world") + " checked=" + (checkedCount + destroyed) +
                " missing_objects=" + missing.Values.Sum() + " missing_prefabs=" + missing.Count + " destroyed_on_zone_load=" + destroyed);
            foreach (System.Collections.Generic.KeyValuePair<int, int> entry in missing.OrderByDescending(pair => pair.Value).Take(100))
                args.Context.AddString("hash=" + entry.Key + " count=" + entry.Value);
        }, isCheat: true);
        new Terminal.ConsoleCommand("cli_player_custom_data", "Read saved custom player fields by key prefix: [prefix]", args =>
        {
            if (Player.m_localPlayer == null) { args.Context.AddString("ERROR: No local player"); return; }
            string prefix = args.Length > 1 ? args[1] : "";
            System.Collections.Generic.KeyValuePair<string, string>[] entries = Player.m_localPlayer.m_customData
                .Where(pair => pair.Key.StartsWith(prefix, StringComparison.Ordinal)).OrderBy(pair => pair.Key).ToArray();
            args.Context.AddString("entries=" + entries.Length);
            foreach (System.Collections.Generic.KeyValuePair<string, string> entry in entries)
                args.Context.AddString(entry.Key + "=" + Format(entry.Value));
        }, isCheat: true);
        new Terminal.ConsoleCommand("cli_status_detail", "Read scalar fields and properties of a local player's named status: <status-name>", args =>
        {
            if (args.Length != 2 || Player.m_localPlayer == null)
            { args.Context.AddString("ERROR: Local player and exact status name required"); return; }
            StatusEffect? status = Player.m_localPlayer.GetSEMan().GetStatusEffect(args[1].GetStableHashCode());
            if (status == null) { args.Context.AddString("ERROR: Status is not active"); return; }
            args.Context.AddString("STATUS_DETAIL name=" + status.name + " type=" + status.GetType().FullName);
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            for (Type? type = status.GetType(); type != null && typeof(StatusEffect).IsAssignableFrom(type); type = type.BaseType)
            {
                foreach (FieldInfo field in type.GetFields(flags).Where(field => Scalar(field.FieldType)).OrderBy(field => field.Name))
                    args.Context.AddString(type.Name + "." + field.Name + "=" + Format(field.GetValue(status)));
                foreach (PropertyInfo property in type.GetProperties(flags).Where(property => Scalar(property.PropertyType) &&
                    property.GetIndexParameters().Length == 0 && property.GetGetMethod(true) != null).OrderBy(property => property.Name))
                {
                    try { args.Context.AddString(type.Name + "." + property.Name + "=" + Format(property.GetValue(status))); }
                    catch (Exception exception) { args.Context.AddString(property.Name + "=<unavailable:" + exception.GetBaseException().GetType().Name + ">"); }
                }
            }
        }, isCheat: true);
        new Terminal.ConsoleCommand("cli_zdo_value", "Read one replicated field: <user:id|self> <string|int|long|float|bool|vector|zdoid> <key>. Missing fields return the game's default.", args =>
        {
            if (args.Length != 4 || ZDOMan.instance == null)
            { args.Context.AddString("ERROR: Expected object ID, type and key in a loaded world"); return; }
            ZDO? record;
            if (args[1] == "self") record = Player.m_localPlayer?.GetComponent<ZNetView>()?.GetZDO();
            else
            {
                string[] parts = args[1].Split(':');
                if (parts.Length != 2 || !long.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out long user) ||
                    !uint.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out uint id))
                { args.Context.AddString("ERROR: Invalid object ID"); return; }
                record = ZDOMan.instance.GetZDO(new ZDOID(user, id));
            }
            if (record == null) { args.Context.AddString("ERROR: Object is not available on this client"); return; }
            string key = args[3];
            object value;
            switch (args[2])
            {
                case "string": value = record.GetString(key); break;
                case "int": value = record.GetInt(key); break;
                case "long": value = record.GetLong(key); break;
                case "float": value = record.GetFloat(key); break;
                case "bool": value = record.GetBool(key); break;
                case "vector": value = record.GetVec3(key, Vector3.zero); break;
                case "zdoid": value = record.GetZDOID(key); break;
                default: args.Context.AddString("ERROR: Unsupported field type"); return;
            }
            args.Context.AddString($"ZDO id={record.m_uid} type={args[2]} key={key} value={Format(value)}");
        }, isCheat: true);
    }

    private static bool Scalar(Type type) => type.IsPrimitive || type.IsEnum || type == typeof(string) || type == typeof(decimal);
    private static string Format(object? value) => Convert.ToString(value, CultureInfo.InvariantCulture)?.Replace("\r", "\\r").Replace("\n", "\\n") ?? "null";
}
