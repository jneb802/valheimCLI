using System.Globalization;
using UnityEngine;

namespace valheimCLI
{
    // Exact-pose placement for set building: the vanilla spawn command always
    // uses the player's position and no rotation, and the hammer ghost follows
    // the camera, so neither can put a wall or an item stand at a chosen pose.
    internal static class PoseSpawnCommands
    {
        internal static void Register()
        {
            _ = new Terminal.ConsoleCommand("cli_place_at", "Spawn a prefab at an exact pose: cli_place_at <prefab> <x> <y|ground> <z> [rotY] [rotX] [rotZ] [frozen]", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (args.Length < 5)
                {
                    args.Context.AddString("Usage: cli_place_at <prefab> <x> <y|ground> <z> [rotY] [rotX] [rotZ] [frozen]");
                    return;
                }

                GameObject? prefab = ZNetScene.instance != null ? ZNetScene.instance.GetPrefab(args[1]) : null;
                if (prefab == null)
                {
                    args.Context.AddString("ERROR: Unknown prefab: " + args[1]);
                    return;
                }

                if (!TryParse(args[2], out float x) || !TryParse(args[4], out float z))
                {
                    args.Context.AddString("ERROR: x and z must be numbers");
                    return;
                }

                float y;
                if (args[3].Equals("ground", System.StringComparison.OrdinalIgnoreCase))
                {
                    y = GroundHeight(x, z);
                }
                else if (!TryParse(args[3], out y))
                {
                    args.Context.AddString("ERROR: y must be a number or 'ground'");
                    return;
                }

                bool frozen = args.Args[args.Length - 1].Equals("frozen", System.StringComparison.OrdinalIgnoreCase);
                if (frozen && prefab.GetComponent<Character>() == null)
                {
                    args.Context.AddString("ERROR: only a creature can be frozen: " + prefab.name);
                    return;
                }

                float rotY = args.Length > 5 && TryParse(args[5], out float parsedY) ? parsedY : 0f;
                float rotX = args.Length > 6 && TryParse(args[6], out float parsedX) ? parsedX : 0f;
                float rotZ = args.Length > 7 && TryParse(args[7], out float parsedZ) ? parsedZ : 0f;

                Vector3 position = new Vector3(x, y, z);
                Quaternion rotation = Quaternion.Euler(rotX, rotY, rotZ);
                GameObject instance = Object.Instantiate(prefab, position, rotation);

                if (frozen)
                {
                    // Before its first physics step: a creature turns upright and falls at once.
                    CustomCommands.FreezeCharacter(instance, position, rotation);
                }

                ZNetView nview = instance.GetComponent<ZNetView>();
                string zdo = nview != null && nview.GetZDO() != null ? nview.GetZDO().m_uid.ToString() : "none";
                args.Context.AddString($"OK: spawned prefab={prefab.name} pos={Format(position)} rot={Format(rotation.eulerAngles)} zdo={zdo} frozen={frozen}");
            }, isCheat: true);

            _ = new Terminal.ConsoleCommand("cli_ground_height", "Report terrain and solid surface heights at a point: cli_ground_height <x> <z>", (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
            {
                if (args.Length < 3 || !TryParse(args[1], out float x) || !TryParse(args[2], out float z))
                {
                    args.Context.AddString("Usage: cli_ground_height <x> <z>");
                    return;
                }

                float ground = GroundHeight(x, z);
                string solid = "none";
                string solidName = "none";
                if (Physics.Raycast(new Vector3(x, ground + 200f, z), Vector3.down, out RaycastHit hit, 400f, ~0, QueryTriggerInteraction.Ignore))
                {
                    solid = hit.point.y.ToString("F2", CultureInfo.InvariantCulture);
                    solidName = hit.collider.transform.root.name;
                }

                args.Context.AddString($"OK: x={x.ToString("F2", CultureInfo.InvariantCulture)} z={z.ToString("F2", CultureInfo.InvariantCulture)} ground={ground.ToString("F2", CultureInfo.InvariantCulture)} solid={solid} solidObject={solidName}");
            });
        }

        private static float GroundHeight(float x, float z)
        {
            Vector3 point = new Vector3(x, 0f, z);
            if (Heightmap.GetHeight(point, out float height))
            {
                return height;
            }

            return ZoneSystem.instance != null ? ZoneSystem.instance.GetGroundHeight(point) : 0f;
        }

        private static bool TryParse(string text, out float value)
        {
            return float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        private static string Format(Vector3 v)
        {
            return string.Format(CultureInfo.InvariantCulture, "{0:F2},{1:F2},{2:F2}", v.x, v.y, v.z);
        }
    }
}
