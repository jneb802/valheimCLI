using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace valheimCLI
{
    // A swarm for a video set: creatures that sit on the walls and the ceiling around a point. A normal spawn
    // turns a creature upright and drops it at once, so each one is frozen in its pose when it is made.
    internal static class SwarmCommands
    {
        private const string Usage = "cli_place_swarm <prefab> <count> <x> <y> <z> <radius> [seed=1] [spacing=1.5]";
        private const float LowestRay = 0.1f; // how far up a ray must point: the floor stays free
        private const int TriesPerCreature = 40;

        internal static void Register()
        {
            _ = new Terminal.ConsoleCommand("cli_place_swarm", "Freeze creatures on the walls and ceiling seen from a point: " + Usage, Place, isCheat: true);
        }

        private static void Place(Terminal.ConsoleEventArgs args)
        {
            GameObject? prefab = args.Length > 1 && ZNetScene.instance != null ? ZNetScene.instance.GetPrefab(args[1]) : null;
            if (prefab == null || prefab.GetComponent<Character>() == null || prefab.GetComponent<Player>() != null)
            {
                args.Context.AddString("ERROR: a creature prefab is required: " + Usage);
                return;
            }

            float[] numbers = new float[7];
            numbers[5] = 1f;
            numbers[6] = 1.5f;
            for (int i = 0; i < numbers.Length; i++)
            {
                bool given = args.Length > i + 2;
                if ((!given && i < 5) || (given && !float.TryParse(args[i + 2], NumberStyles.Float, CultureInfo.InvariantCulture, out numbers[i])))
                {
                    args.Context.AddString("ERROR: numbers are required: " + Usage);
                    return;
                }
            }

            int count = (int)numbers[0];
            float radius = numbers[4];
            if (count < 1 || count > 100 || !(radius > 0f && radius <= 100f))
            {
                args.Context.AddString("ERROR: count is 1 to 100 and radius is above 0 and at most 100");
                return;
            }

            Vector3 origin = new Vector3(numbers[1], numbers[2], numbers[3]);
            float spacing = numbers[6];
            int mask = LayerMask.GetMask("Default", "static_solid", "Default_small", "piece", "terrain");
            System.Random random = new System.Random((int)numbers[5]);
            List<Vector3> taken = new List<Vector3>();
            for (int tries = 0; taken.Count < count && tries < count * TriesPerCreature; tries++)
            {
                float up = LowestRay + (1f - LowestRay) * (float)random.NextDouble();
                float turn = (float)random.NextDouble() * Mathf.PI * 2f;
                float flat = Mathf.Sqrt(1f - up * up);
                Vector3 direction = new Vector3(Mathf.Cos(turn) * flat, up, Mathf.Sin(turn) * flat);
                float spin = (float)random.NextDouble() * 360f;
                if (!Physics.Raycast(origin, direction, out RaycastHit hit, radius, mask, QueryTriggerInteraction.Ignore)) continue;
                if (taken.Exists(other => Vector3.Distance(other, hit.point) < spacing)) continue;

                Quaternion rotation = Quaternion.AngleAxis(spin, hit.normal) * Quaternion.FromToRotation(Vector3.up, hit.normal);
                GameObject creature = Object.Instantiate(prefab, hit.point, rotation);
                CustomCommands.FreezeCharacter(creature, hit.point, rotation);
                taken.Add(hit.point);
                args.Context.AddString(string.Format(CultureInfo.InvariantCulture, "PLACED {0} pos={1:F2},{2:F2},{3:F2} up={4:F2} on={5}",
                    prefab.name, hit.point.x, hit.point.y, hit.point.z, hit.normal.y, hit.collider.name));
            }

            args.Context.AddString($"{(taken.Count == count ? "OK" : "ERROR: too few free surfaces")}: placed={taken.Count} of={count}");
        }
    }
}
