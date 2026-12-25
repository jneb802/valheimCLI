using System;
using System.Globalization;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace valheimCLI;

internal static class EncounterValidationCommands
{
    internal static void Register()
    {
        new Terminal.ConsoleCommand("cli_spawn_location", "Create a saved test location at the player: <name>", args =>
        {
            if (args.Length != 2 || Player.m_localPlayer == null)
                throw new InvalidOperationException("Use cli_spawn_location <name> while in a world.");
            ZoneSystem.ZoneLocation location = ZoneSystem.instance.GetLocation(args[1]);
            if (location == null) throw new InvalidOperationException("Unknown location: " + args[1]);
            MethodInfo spawn = typeof(ZoneSystem).GetMethod("SpawnLocation", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;
            spawn.Invoke(ZoneSystem.instance, new object[] { location, 12345, Player.m_localPlayer.transform.position,
                Quaternion.identity, ZoneSystem.SpawnMode.Full, new System.Collections.Generic.List<GameObject>(), true });
            args.Context.AddString("Created test location " + args[1]);
        }, isCheat: true);
        new Terminal.ConsoleCommand("cli_recipe_state", "Inspect registered recipes for an item: <prefab>", args =>
        {
            if (args.Length != 2 || ObjectDB.instance == null) return;
            Recipe[] recipes = ObjectDB.instance.m_recipes.Where(r => r != null && r.m_item != null && r.m_item.name == args[1]).ToArray();
            args.Context.AddString("recipes=" + recipes.Length);
            foreach (Recipe recipe in recipes)
                args.Context.AddString($"recipe={recipe.name} enabled={recipe.m_enabled} station={recipe.m_craftingStation?.name} level={recipe.m_minStationLevel} resources=" +
                    string.Join(",", recipe.m_resources.Select(r => r.m_resItem.name + ":" + r.m_amount)));
        });
        new Terminal.ConsoleCommand("cli_craft_ui", "Select an available recipe in the open crafting UI: <prefab> [craft]", args =>
        {
            if (args.Length < 2 || Player.m_localPlayer == null || !InventoryGui.IsVisible())
            { args.Context.AddString("ERROR: Open a crafting station first"); return; }
            InventoryGui gui = InventoryGui.instance;
            int index = gui.m_availableRecipes.FindIndex(pair => pair.Recipe != null && pair.Recipe.m_item.name == args[1] && pair.ItemData == null);
            if (index < 0) { args.Context.AddString("ERROR: Recipe is not available in the current crafting UI"); return; }
            gui.SetRecipe(index, true);
            gui.UpdateRecipe(Player.m_localPlayer, 0);
            bool allowed = gui.m_craftButton.IsInteractable();
            args.Context.AddString($"selected={args[1]} canCraft={allowed}");
            if (allowed && args.Length > 2 && args[2] == "craft") gui.m_craftButton.onClick.Invoke();
        });
        new Terminal.ConsoleCommand("cli_creature_scaling", "Read nearby creatures' live health, attack level factor, and movement speed", args =>
        {
            if (Player.m_localPlayer == null) return;
            foreach (Character character in Character.GetAllCharacters().Where(c => !c.IsPlayer() && Vector3.Distance(c.transform.position, Player.m_localPlayer.transform.position) < 100))
            {
                Attack probe = new();
                AccessTools.Field(typeof(Attack), "m_character").SetValue(probe, character);
                float damageFactor = (float)AccessTools.Method(typeof(Attack), "GetLevelDamageFactor").Invoke(probe, null);
                args.Context.AddString($"creature={character.name} level={character.GetLevel()} maxHealth={character.GetMaxHealth():F2} attackLevelFactor={damageFactor:F4} runSpeed={character.m_runSpeed:F3} faction={character.m_faction} dropComponent={character.GetComponent<CharacterDrop>() != null}");
                Type? sls = Type.GetType("StarLevelSystem.modules.APIReciever, StarLevelSystem", false);
                MethodInfo? modifiers = sls?.GetMethod("GetAllModifiersForCreature", BindingFlags.Public | BindingFlags.Static);
                if (modifiers != null)
                {
                    try
                    {
                        System.Collections.IDictionary? values = modifiers.Invoke(null, new object[] { character }) as System.Collections.IDictionary;
                        string names = values == null ? "unavailable" : string.Join(",", values.Keys.Cast<object>().Select(key => key + ":" + values[key]));
                        args.Context.AddString($"creature={character.name} slsModifiers={names}");
                    }
                    catch (Exception exception) { args.Context.AddString("ERROR: SLS modifier inspection: " + exception.GetBaseException().Message); }
                }
            }
        });
        new Terminal.ConsoleCommand("cli_creature_allegiance", "Report nearby creatures' faction, tamed state, encounter tag, and whether they treat the player as an enemy: [radius]", args =>
        {
            Player? player = Player.m_localPlayer;
            if (player == null) { args.Context.AddString("ERROR: No player"); return; }
            float radius = 30;
            if (args.Length > 1 && (!float.TryParse(args[1], NumberStyles.Float, CultureInfo.InvariantCulture, out radius) ||
                float.IsNaN(radius) || radius <= 0 || radius > 200))
            { args.Context.AddString("ERROR: Radius must be 0–200 metres"); return; }
            foreach (Character character in Character.GetAllCharacters().Where(c => !c.IsPlayer() &&
                Vector3.Distance(c.transform.position, player.transform.position) <= radius))
            {
                ZDO? record = character.GetComponent<ZNetView>()?.GetZDO();
                BaseAI? ai = character.GetBaseAI();
                Character? target = ai?.GetTargetCreature();
                args.Context.AddString($"creature={character.name} id={record?.m_uid} hp={character.GetHealth():F0} faction={character.m_faction} " +
                    $"tamed={character.IsTamed()} encounter={record?.GetString("VE_Encounter") ?? ""} huntPlayer={ai?.HuntPlayer() ?? false} " +
                    $"enemyOfPlayer={BaseAI.IsEnemy(character, player)} target={(target == null ? "none" : target.name)}");
            }
        }, isCheat: true);
        new Terminal.ConsoleCommand("cli_epicloot_table_level", "Set nearby table feature for test setup: <feature-name> <level>", args =>
        {
            if (args.Length != 3 || Player.m_localPlayer == null || !int.TryParse(args[2], out int level)) return;
            Component? table = UnityEngine.Object.FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None)
                .Where(c => c.GetType().FullName == "EpicLoot_UnityLib.EnchantingTable" && Vector3.Distance(c.transform.position, Player.m_localPlayer.transform.position) < 5).FirstOrDefault();
            MethodInfo? method = table?.GetType().GetMethod("SetFeatureLevel");
            if (method == null) { args.Context.AddString("ERROR: No nearby table"); return; }
            object feature = Enum.Parse(method.GetParameters()[0].ParameterType, args[1]);
            method.Invoke(table, new object[] { feature, level });
            args.Context.AddString("Set table feature " + args[1] + "=" + level);
        });
        new Terminal.ConsoleCommand("cli_epicloot_enchant_ui", "Select a sigil/item in the open enchanting table: <prefab> <rarity> [craft]", args =>
        {
            if (args.Length < 3 || !int.TryParse(args[2], out int rarity)) return;
            Type? uiType = Type.GetType("EpicLoot_UnityLib.EnchantingTableUI, EpicLoot");
            object? ui = uiType?.GetProperty("instance")?.GetValue(null);
            if (ui == null) { args.Context.AddString("ERROR: Open the enchanting table first"); return; }
            Array panels = (Array)uiType!.GetField("Panels")!.GetValue(ui);
            Component? panel = panels.Cast<Component>().FirstOrDefault(p => p.GetType().Name == "EnchantUI");
            if (panel == null) return;
            int index = Array.IndexOf(panels, panel);
            TabHandler tabs = (TabHandler)uiType.GetField("TabHandler")!.GetValue(ui);
            tabs.SetActiveTab(index);
            Type type = panel.GetType();
            object buttons = type.GetField("RarityButtons")!.GetValue(panel);
            UnityEngine.UI.Toggle[] toggles = ((System.Collections.IEnumerable)buttons).Cast<UnityEngine.UI.Toggle>().ToArray();
            if (rarity < 0 || rarity >= toggles.Length) return;
            toggles[rarity].isOn = true;
            object list = AccessTools.Field(type, "AvailableItems").GetValue(panel);
            Transform container = (Transform)list.GetType().GetField("ListContainer")!.GetValue(list);
            bool selected = false;
            foreach (Transform row in container)
            {
                Component? element = row.GetComponents<Component>().FirstOrDefault(c => c != null && c.GetType().Name == "MultiSelectItemListElement");
                if (element == null) continue;
                object data = AccessTools.Field(element.GetType(), "_item").GetValue(element);
                ItemDrop.ItemData? item = data?.GetType().GetMethod("GetItem")?.Invoke(data, null) as ItemDrop.ItemData;
                if (item?.m_dropPrefab?.name != args[1]) continue;
                element.GetType().GetMethod("SelectQuantity")!.Invoke(element, new object[] { 1, true });
                selected = true; break;
            }
            UnityEngine.UI.Button button = (UnityEngine.UI.Button)AccessTools.Field(type, "MainButton").GetValue(panel);
            args.Context.AddString($"selected={selected} canCraft={button.IsInteractable()}");
            if (selected && button.IsInteractable() && args.Length > 3 && args[3] == "craft") button.onClick.Invoke();
        });
        new Terminal.ConsoleCommand("cli_navigation_to_player", "Report nearby creatures and their full path to the player", args =>
        {
            if (Player.m_localPlayer == null || Pathfinding.instance == null) return;
            foreach (Character character in Character.GetAllCharacters().Where(c => !c.IsPlayer() && Vector3.Distance(c.transform.position, Player.m_localPlayer.transform.position) < 100))
            {
                System.Collections.Generic.List<Vector3> path = new();
                bool found = Pathfinding.instance.GetPath(character.transform.position, Player.m_localPlayer.transform.position,
                    path, character.GetComponent<BaseAI>()?.m_pathAgentType ?? Pathfinding.AgentType.Humanoid, true);
                args.Context.AddString($"creature={character.name} position={character.transform.position:F2} hp={character.GetHealth():F1} level={character.GetLevel()} fullPath={found} corners={path.Count}");
            }
        });
        new Terminal.ConsoleCommand("cli_item_custom_data", "Set first matching inventory item's custom data: <prefab> <key> <value>", args =>
        {
            if (args.Length != 4 || Player.m_localPlayer == null) return;
            ItemDrop.ItemData? item = Player.m_localPlayer.GetInventory().GetAllItems().FirstOrDefault(i => i.m_dropPrefab?.name == args[1]);
            if (item == null) { args.Context.AddString("ERROR: item absent"); return; }
            item.m_customData[args[2]] = args[3];
            args.Context.AddString("Updated " + args[2]);
        });
        new Terminal.ConsoleCommand("cli_epicloot_item", "Read Epic Loot eligibility and magic data: <prefab>", args =>
        {
            if (args.Length != 2 || Player.m_localPlayer == null) return;
            ItemDrop.ItemData? item = Player.m_localPlayer.GetInventory().GetAllItems().FirstOrDefault(i => i.m_dropPrefab?.name == args[1]);
            Type? api = Type.GetType("EpicLoot.API, EpicLoot");
            if (item == null || api == null) { args.Context.AddString("ERROR: item or Epic Loot absent"); return; }
            args.Context.AddString("eligible=" + api.GetMethod("CanBeMagicItem")?.Invoke(null, new object[] { item }));
            args.Context.AddString("magic=" + api.GetMethod("GetMagicItemJson")?.Invoke(null, new object[] { item }));
            args.Context.AddString("tooltip=" + Localization.instance.Localize(item.GetTooltip()).Replace("\n", " | "));
            args.Context.AddString("custom=" + string.Join(";", item.m_customData.Where(p => p.Key.Contains("ValheimEndgame")).Select(p => p.Key + "=" + p.Value)));
        });
        new Terminal.ConsoleCommand("cli_epicloot_roll", "Roll first matching inventory item through Epic Loot API: <prefab> <rarity ordinal>", args =>
        {
            if (args.Length != 3 || Player.m_localPlayer == null || !int.TryParse(args[2], out int rarity)) return;
            ItemDrop.ItemData? item = Player.m_localPlayer.GetInventory().GetAllItems().FirstOrDefault(i => i.m_dropPrefab?.name == args[1]);
            Type? api = Type.GetType("EpicLoot.API, EpicLoot");
            if (item == null || api == null) { args.Context.AddString("ERROR: item or Epic Loot absent"); return; }
            args.Context.AddString("rolled=" + api.GetMethod("TryMakeMagicItem")?.Invoke(null, new object[] { item, rarity, 0f, "" }));
        });
        new Terminal.ConsoleCommand("cli_hover_state", "Report the player's actual crosshair interaction target", args =>
        {
            GameObject? target = Player.m_localPlayer?.GetHoverObject();
            if (target == null) { args.Context.AddString("hover=none"); return; }
            Hoverable? hover = target.GetComponentInParent<Hoverable>();
            args.Context.AddString($"hover={target.name} text={hover?.GetHoverText()}");
        });
        new Terminal.ConsoleCommand("cli_container_items", "Read a nearby container inventory: [radius]", args =>
        {
            if (Player.m_localPlayer == null) { args.Context.AddString("ERROR: No player"); return; }
            float radius = 5;
            if (args.Length > 1 && (!float.TryParse(args[1], NumberStyles.Float, CultureInfo.InvariantCulture, out radius) ||
                float.IsNaN(radius) || radius <= 0 || radius > 100))
            { args.Context.AddString("ERROR: Radius must be 0–100 metres"); return; }
            Container? container = UnityEngine.Object.FindObjectsByType<Container>(FindObjectsSortMode.None)
                .Where(c => Vector3.Distance(c.transform.position, Player.m_localPlayer.transform.position) <= radius)
                .OrderBy(c => Vector3.Distance(c.transform.position, Player.m_localPlayer.transform.position)).FirstOrDefault();
            if (container == null) { args.Context.AddString("ERROR: No container in range"); return; }
            args.Context.AddString($"container={container.name} position={container.transform.position:F2}");
            foreach (ItemDrop.ItemData item in container.GetInventory().GetAllItems())
                args.Context.AddString($"prefab={item.m_dropPrefab?.name} count={item.m_stack} quality={item.m_quality}");
        });
        new Terminal.ConsoleCommand("cli_take_all", "Use Take All in the currently open container", args =>
        {
            if (Player.m_localPlayer == null || InventoryGui.instance == null || !InventoryGui.IsVisible())
            { args.Context.AddString("ERROR: Open a container first"); return; }
            InventoryGui.instance.OnTakeAll();
            args.Context.AddString("Take All requested");
        });
        new Terminal.ConsoleCommand("cli_container_put", "Move one inventory stack into the open container, as Ctrl+click does: <item-prefab>", args =>
        {
            if (args.Length != 2 || Player.m_localPlayer == null || InventoryGui.instance == null || !InventoryGui.instance.IsContainerOpen())
            { args.Context.AddString("ERROR: Open a container and specify an item prefab"); return; }
            Inventory inventory = Player.m_localPlayer.GetInventory();
            ItemDrop.ItemData? item = inventory.GetAllItems().FirstOrDefault(i => i.m_dropPrefab != null && i.m_dropPrefab.name == args[1]);
            if (item == null) { args.Context.AddString("ERROR: Item absent from inventory"); return; }
            int before = inventory.CountItems(item.m_shared.m_name);
            InventoryGrid grid = (InventoryGrid)AccessTools.Field(typeof(InventoryGui), "m_playerGrid").GetValue(InventoryGui.instance);
            AccessTools.Method(typeof(InventoryGui), "OnSelectedItem")
                .Invoke(InventoryGui.instance, new object[] { grid, item, item.m_gridPos, InventoryGrid.Modifier.Move });
            args.Context.AddString($"Container put prefab={args[1]} moved={before - inventory.CountItems(item.m_shared.m_name)}");
        });
        new Terminal.ConsoleCommand("cli_interact_component", "Interact with nearby component as the player does on E (turns to it and plays the interact animation): <type-name> [radius]", args =>
        {
            MonoBehaviour? target = Find(args, 1, 2);
            if (target is not Interactable) { args.Context.AddString("ERROR: Target is not interactable"); return; }
            // Player.Interact is the key-press path: it skips during an attack or dodge, calls Interactable.Interact,
            // and on success plays DoInteractAnimation.
            AccessTools.Method(typeof(Player), "Interact", new[] { typeof(GameObject), typeof(bool), typeof(bool) })
                .Invoke(Player.m_localPlayer, new object[] { target.gameObject, false, false });
            args.Context.AddString($"Interact {target.name}: sent through Player.Interact");
        });
        new Terminal.ConsoleCommand("cli_use_item_on", "Use one inventory item on a component: <item-prefab> <type-name> [radius]", args =>
        {
            MonoBehaviour? target = Find(args, 2, 3);
            if (target is not Interactable interactable) { args.Context.AddString("ERROR: Target is not interactable"); return; }
            ItemDrop.ItemData? item = Player.m_localPlayer.GetInventory().GetAllItems().FirstOrDefault(i => i.m_dropPrefab != null && i.m_dropPrefab.name == args[1]);
            if (item == null) { args.Context.AddString("ERROR: Item absent from inventory"); return; }
            bool result = interactable.UseItem(Player.m_localPlayer, item);
            args.Context.AddString($"UseItem {item.m_dropPrefab.name} on {target.name}: {result}");
        });
        new Terminal.ConsoleCommand("cli_buy_store_item", "Buy an item through the open store: <item-prefab>", args =>
        {
            if (args.Length != 2 || Player.m_localPlayer == null || StoreGui.instance == null || !StoreGui.IsVisible())
            { args.Context.AddString("ERROR: Open a trader and specify an item prefab"); return; }
            Trader trader = (Trader)AccessTools.Field(typeof(StoreGui), "m_trader").GetValue(StoreGui.instance);
            Trader.TradeItem? item = trader.GetAvailableItems().FirstOrDefault(i => i.m_prefab != null && i.m_prefab.name == args[1]);
            if (item == null) { args.Context.AddString("ERROR: Trader does not sell this item"); return; }
            Inventory inventory = Player.m_localPlayer.GetInventory();
            int before = inventory.GetAllItems().Where(i => i.m_dropPrefab != null && i.m_dropPrefab.name == args[1]).Sum(i => i.m_stack);
            AccessTools.Field(typeof(StoreGui), "m_selectedItem").SetValue(StoreGui.instance, item);
            StoreGui.instance.OnBuyItem();
            int after = inventory.GetAllItems().Where(i => i.m_dropPrefab != null && i.m_dropPrefab.name == args[1]).Sum(i => i.m_stack);
            args.Context.AddString($"Store purchase prefab={args[1]} before={before} after={after} received={after - before}");
        });
        new Terminal.ConsoleCommand("cli_inventory_items", "List inventory prefab, count, quality, and custom-data keys", args =>
        {
            if (Player.m_localPlayer == null) { args.Context.AddString("ERROR: No player"); return; }
            foreach (ItemDrop.ItemData item in Player.m_localPlayer.GetInventory().GetAllItems())
                args.Context.AddString($"prefab={item.m_dropPrefab?.name} count={item.m_stack} quality={item.m_quality} customKeys={string.Join(",", item.m_customData.Keys)}");
        });
    }

    private static MonoBehaviour? Find(Terminal.ConsoleEventArgs args, int typeIndex, int radiusIndex, float maxRadius = 100)
    {
        if (Player.m_localPlayer == null || args.Length <= typeIndex)
        { args.Context.AddString("ERROR: Player and component type required"); return null; }
        float radius = 5;
        if (args.Length > radiusIndex && !float.TryParse(args[radiusIndex], NumberStyles.Float, CultureInfo.InvariantCulture, out radius))
        { args.Context.AddString("ERROR: Invalid radius"); return null; }
        if (float.IsNaN(radius) || radius <= 0 || radius > maxRadius) { args.Context.AddString($"ERROR: Radius must be 0–{maxRadius} metres"); return null; }
        MonoBehaviour? target = UnityEngine.Object.FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None)
            .Where(c => c.GetType().Name == args[typeIndex] || c.GetType().FullName == args[typeIndex])
            .Where(c => Vector3.Distance(c.transform.position, Player.m_localPlayer.transform.position) <= radius)
            .OrderBy(c => Vector3.Distance(c.transform.position, Player.m_localPlayer.transform.position)).FirstOrDefault();
        if (target == null) args.Context.AddString("ERROR: No matching component in range");
        return target;
    }
}
