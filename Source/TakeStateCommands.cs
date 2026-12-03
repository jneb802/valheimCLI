using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace valheimCLI
{
    /// <summary>
    /// cli_state: one read-only fingerprint of what a take would show and how the player is set, so a capture tool can
    /// compare the set with its plan before it records. It changes nothing.
    /// </summary>
    internal static class TakeStateCommands
    {
        /// <summary>The ZDO string cameraTools' ct_stage writes on every object a scene spawns.</summary>
        private const string TakeKey = "ct_take";
        private static readonly CultureInfo Ci = CultureInfo.InvariantCulture;

        internal static void Register()
        {
            new Terminal.ConsoleCommand("cli_state", "Read-only take state: cli_state [radius=40] [x z] - time, environment, HUD, player modes and gear, and every creature, item drop, ragdoll and take-tagged object within the radius in 3D", args =>
            {
                try
                {
                    foreach (string line in Run(args)) args.Context.AddString(line);
                }
                catch (Exception error) { args.Context.AddString("ERROR: " + error.Message); }
            });
        }

        private static IEnumerable<string> Run(Terminal.ConsoleEventArgs args)
        {
            Player player = Player.m_localPlayer ?? throw new InvalidOperationException("Load a world first");
            EnvMan env = EnvMan.instance ?? throw new InvalidOperationException("The environment is not loaded");
            float radius = args.Length > 1 ? Number(args[1]) : 40f;
            if (radius <= 0f || radius > 500f) throw new ArgumentException("radius is from 0 to 500 m");
            Vector3 centre = args.Length > 3 ? new Vector3(Number(args[2]), player.transform.position.y, Number(args[3])) : player.transform.position;
            // A 3D sphere, as ct_stage clear uses: a dungeon floor is about 5000 m above the terrain it sits over.
            bool Near(Vector3 at) => Vector3.Distance(at, centre) <= radius;

            List<string> actors = new(), drops = new(), ragdolls = new(), tagged = new();
            foreach (ZNetView view in ZNetScene.instance.m_instances.Values)
            {
                if (view == null || !view.IsValid() || !Near(view.transform.position)) continue;
                string prefab = Prefab(view.gameObject);
                string tag = view.GetZDO().GetString(TakeKey);
                string where = Point(view.transform.position);
                if (view.GetComponent<Character>() is Character character)
                {
                    if (character.IsPlayer()) continue;
                    actors.Add($"actor prefab={prefab} pos={where} facing={character.transform.eulerAngles.y.ToString("F0", Ci)} health={character.GetHealth().ToString("F0", Ci)} dead={Flag(character.IsDead())} tamed={Flag(character.IsTamed())} tag={Text(tag)}");
                }
                else if (view.GetComponent<ItemDrop>() != null) drops.Add($"drop prefab={prefab} pos={where} tag={Text(tag)}");
                else if (view.GetComponent<Ragdoll>() != null) ragdolls.Add($"ragdoll prefab={prefab} pos={where}");
                else if (tag.Length > 0) tagged.Add($"tagged prefab={prefab} pos={where} tag={tag}");
            }
            Heightmap.Biome biome = WorldGenerator.instance != null ? WorldGenerator.instance.GetBiome(centre) : Heightmap.Biome.None;
            // The environments the game can choose for this biome (EnvMan's biome setup), so a tool can refuse one that does not belong.
            string biomeEnvironments = string.Join(",", env.m_biomes.Where(setup => setup.m_biome == biome).SelectMany(setup => setup.m_environments).Select(e => e.m_environment).Distinct().OrderBy(n => n));
            string gear = string.Join(",", player.GetInventory().GetEquippedItems().Select(i => i.m_dropPrefab != null ? i.m_dropPrefab.name : i.m_shared.m_name).OrderBy(n => n));
            string world = WorldGenerator.instance?.m_world?.m_name ?? "";
            yield return "OK: state"
                         + $" world={Text(world)} centre={Point(centre)} radius={radius.ToString("F0", Ci)} biome={biome}"
                         + $" time_of_day={env.GetDayFraction().ToString("F3", Ci)} debug_time={Flag(env.m_debugTimeOfDay)}"
                         + $" environment={Text(env.GetCurrentEnvironment()?.m_name)} debug_env={Text(env.m_debugEnv)} biome_environments={Text(biomeEnvironments)}"
                         + $" hud={(Hud.instance != null && Hud.instance.m_userHidden ? "hidden" : "shown")} freefly={Flag(GameCamera.InFreeFly())}"
                         + $" fly={Flag(player.IsDebugFlying())} god={Flag(player.InGodMode())} ghost={Flag(player.InGhostMode())}"
                         + $" player={Point(player.transform.position)} gear={Text(gear)}"
                         + $" actors={actors.Count} drops={drops.Count} ragdolls={ragdolls.Count} tagged={tagged.Count}";
            foreach (string line in actors.Concat(drops).Concat(ragdolls).Concat(tagged)) yield return line;
        }

        private static float Number(string text) =>
            float.TryParse(text, NumberStyles.Float, Ci, out float value) ? value : throw new ArgumentException($"'{text}' is not a number");

        private static string Prefab(GameObject gameObject) => Utils.GetPrefabName(gameObject);
        private static string Point(Vector3 v) => $"{v.x.ToString("F1", Ci)},{v.y.ToString("F1", Ci)},{v.z.ToString("F1", Ci)}";
        private static string Flag(bool value) => value ? "true" : "false";
        private static string Text(string? value) => string.IsNullOrEmpty(value) ? "none" : value!.Replace(' ', '_');
    }
}
