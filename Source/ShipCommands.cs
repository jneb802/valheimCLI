using System;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace valheimCLI;

[HarmonyPatch(typeof(Ship), nameof(Ship.CustomFixedUpdate))]
internal static class ShipCommands
{
    private const string Usage = "cli_ship_sail <half|full|slow|back> <rudder -1..1> <seconds> or cli_ship_sail stop";
    private static Ship? active;
    private static SailOrder order = new();
    private static float remaining;
    private static Ship.Speed speed;

    internal static void Register()
    {
        _ = new Terminal.ConsoleCommand("cli_ship_sail",
            "Steer the nearest owned ship while aboard. Slow/back require the helm. Headwind stalls sails. Use wind <angle> <intensity> or resetwind. " + Usage,
            args => Run(args.Args, args.Context.AddString), isCheat: true);
    }

    private static void Run(string[] args, Action<string> output)
    {
        if (!SailOrder.TryParse(args, out SailOrder next))
        {
            output("Usage: " + Usage);
            return;
        }
        Player player = Player.m_localPlayer;
        if (!player) { output("ERROR: No local player"); return; }
        Ship? ship = active ? active : UnityEngine.Object.FindObjectsByType<Ship>(FindObjectsSortMode.None)
            .Where(s => s.IsPlayerInBoat(player))
            .OrderBy(s => (s.transform.position - player.transform.position).sqrMagnitude).FirstOrDefault();
        if (!ship) { output("ERROR: Board a ship first"); return; }
        string? error = Check(ship, next);
        if (error != null) { output("ERROR: " + error); return; }

        order = next;
        speed = (Ship.Speed)Enum.Parse(typeof(Ship.Speed), next.Speed, true);
        remaining = next.Seconds;
        active = ship;
        Apply(ship);
        output($"OK: {ship.name} speed={speed} rudder={order.Rudder} seconds={remaining} windFactor={ship.GetWindAngleFactor():F2}");
    }

    private static string? Check(Ship ship, SailOrder request)
    {
        if (!ship.IsOwner()) return request.Check(false, false, false, false);
        Player player = Player.m_localPlayer;
        bool helm = ship.m_shipControlls.HaveValidUser();
        return request.Check(true, player && ship.IsPlayerInBoat(player), helm,
            helm && (!player || ship.m_shipControlls.GetUser() != player.GetPlayerID()));
    }

    // Apply after player input and before Ship publishes controls and calculates forces.
    private static void Prefix(Ship __instance, float fixedDeltaTime)
    {
        if (__instance != active) return;
        string? error = Check(__instance, order);
        if (error != null)
        {
            if (__instance.IsOwner() && !__instance.m_shipControlls.HaveValidUser())
            {
                remaining = 0;
                Apply(__instance);
            }
            active = null;
            valheimCLIPlugin.Log.LogWarning("cli_ship_sail cancelled: " + error);
            return;
        }
        Apply(__instance);
        remaining -= fixedDeltaTime;
    }

    private static void Apply(Ship ship)
    {
        bool stop = remaining <= 0;
        ship.m_speed = stop ? Ship.Speed.Stop : speed;
        ship.m_rudderValue = stop ? 0f : order.Rudder;
        if (stop) active = null;
    }
}
