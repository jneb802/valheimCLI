using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEngine;

namespace valheimCLI
{
    /// <summary>
    /// Exports every build piece of every build tool (hammer, hoe, cultivator, serving tray and so on) as one JSON
    /// catalog with snap points, bounds, colliders, material, support, station, costs, comfort and placement flags,
    /// plus one icon PNG per piece. The values are read from the loaded prefabs, so they match the running game.
    /// </summary>
    public static class PieceCatalogCommands
    {
        private const int SchemaVersion = 1;

        // SE_Rested.c_ComfortRadius is a const, so it is not readable at run time.
        private const float ComfortRadius = 10f;

        private static readonly MethodInfo? MaterialPropertiesMethod = typeof(WearNTear).GetMethod("GetMaterialProperties", BindingFlags.Instance | BindingFlags.NonPublic);

        internal static void Register()
        {
            _ = new Terminal.ConsoleCommand(
                "cli_piece_catalog",
                "Export all build pieces with snap points, bounds, costs and icons: cli_piece_catalog <outDir> [noicons]",
                (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
                {
                    if (args.Length < 2)
                    {
                        args.Context.AddString("Usage: cli_piece_catalog <outDir> [noicons]");
                        return;
                    }

                    bool icons = !args.Args.Skip(2).Any(arg => arg.Equals("noicons", StringComparison.OrdinalIgnoreCase));
                    Export(args[1], icons, args.Context.AddString);
                });
        }

        private static void Export(string outDir, bool writeIcons, Action<string> output)
        {
            if (ObjectDB.instance == null || ZNetScene.instance == null || Localization.instance == null)
            {
                output("cli_piece_catalog failed: ObjectDB, ZNetScene or Localization is not ready. Load a world first.");
                return;
            }

            Directory.CreateDirectory(outDir);
            string iconDir = Path.Combine(outDir, "icons");
            if (writeIcons)
            {
                Directory.CreateDirectory(iconDir);
            }

            List<(string Tool, PieceTable Table)> tables = new();
            foreach (GameObject itemPrefab in ObjectDB.instance.m_items)
            {
                PieceTable? table = itemPrefab != null ? itemPrefab.GetComponent<ItemDrop>()?.m_itemData?.m_shared?.m_buildPieces : null;
                if (table != null && !tables.Any(entry => entry.Table == table))
                {
                    tables.Add((itemPrefab!.name, table));
                }
            }

            JsonWriter json = new();
            json.BeginObject();
            json.Field("schema", SchemaVersion);
            json.Field("game_version", Version.GetVersionString());
            json.Field("language", Localization.instance.GetSelectedLanguage());
            json.Field("exported_utc", DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture));
            json.Field("placement_rotation_step_degrees", 22.5f);
            json.Field("snap_search_radius_m", 0.5f);

            json.Key("tools");
            json.BeginArray();
            foreach ((string tool, PieceTable table) in tables)
            {
                json.BeginObject();
                json.Field("tool", tool);
                json.Field("name", Localize(ObjectDB.instance.GetItemPrefab(tool)?.GetComponent<ItemDrop>()?.m_itemData?.m_shared?.m_name));
                json.Field("piece_count", table.m_pieces.Count(piece => piece != null));
                json.Key("categories");
                json.BeginArray();
                for (int i = 0; i < table.m_categories.Count; i++)
                {
                    json.BeginObject();
                    json.Field("category", table.m_categories[i].ToString());
                    json.Field("label", i < table.m_categoryLabels.Count ? Localize(table.m_categoryLabels[i]) : null);
                    json.EndObject();
                }

                json.EndArray();
                json.EndObject();
            }

            json.EndArray();

            json.Key("materials");
            json.BeginObject();
            foreach (WearNTear.MaterialType material in Enum.GetValues(typeof(WearNTear.MaterialType)))
            {
                json.Key(material.ToString());
                WriteMaterialSupport(json, material);
            }

            json.EndObject();

            SE_Rested? rested = ObjectDB.instance.m_StatusEffects.OfType<SE_Rested>().FirstOrDefault();
            json.Key("rested");
            json.BeginObject();
            json.Field("comfort_radius_m", ComfortRadius);
            if (rested != null)
            {
                json.Field("base_ttl_s", rested.m_baseTTL);
                json.Field("ttl_per_comfort_level_s", rested.m_TTLPerComfortLevel);
            }

            json.EndObject();

            int pieceCount = 0;
            int iconCount = 0;
            HashSet<string> seen = new(StringComparer.Ordinal);
            json.Key("pieces");
            json.BeginArray();
            foreach ((string tool, PieceTable table) in tables)
            {
                for (int order = 0; order < table.m_pieces.Count; order++)
                {
                    GameObject prefab = table.m_pieces[order];
                    Piece? piece = prefab != null ? prefab.GetComponent<Piece>() : null;
                    if (piece == null || !seen.Add(tool + "/" + prefab!.name))
                    {
                        continue;
                    }

                    string? icon = null;
                    if (writeIcons && piece.m_icon != null)
                    {
                        try
                        {
                            Texture2D image = ItemIconCommands.ReadSprite(piece.m_icon);
                            icon = "icons/" + prefab.name + ".png";
                            File.WriteAllBytes(Path.Combine(iconDir, prefab.name + ".png"), image.EncodeToPNG());
                            UnityEngine.Object.Destroy(image);
                            iconCount++;
                        }
                        catch (Exception ex)
                        {
                            output($"icon failed {prefab.name}: {ex.Message}");
                            icon = null;
                        }
                    }

                    WritePiece(json, tool, order, prefab, piece, icon);
                    pieceCount++;
                }
            }

            json.EndArray();
            json.EndObject();

            string path = Path.Combine(outDir, "pieces.json");
            File.WriteAllText(path, json.ToString(), new UTF8Encoding(false));
            output($"cli_piece_catalog wrote {pieceCount} piece(s) from {tables.Count} tool(s) and {iconCount} icon(s) to {path}");
        }

        private static void WritePiece(JsonWriter json, string tool, int order, GameObject prefab, Piece piece, string? icon)
        {
            Transform root = prefab.transform;
            Matrix4x4 toPiece = Matrix4x4.Scale(root.localScale) * root.worldToLocalMatrix;
            WearNTear? wear = prefab.GetComponent<WearNTear>();
            HashSet<Transform> excluded = ExcludedRoots(prefab, wear);

            json.BeginObject();
            json.Field("prefab", prefab.name);
            json.Field("name", Localize(piece.m_name));
            json.Field("name_token", piece.m_name);
            json.Field("description", Localize(piece.m_description));
            json.Field("tool", tool);
            json.Field("table_order", order);
            json.Field("category", piece.m_category.ToString());
            json.Field("enabled", piece.m_enabled);
            json.Field("icon", icon);
            json.Field("scale", root.localScale);

            json.Key("snap_points");
            json.BeginArray();
            for (int i = 0; i < root.childCount; i++)
            {
                Transform child = root.GetChild(i);
                if (!child.CompareTag("snappoint"))
                {
                    continue;
                }

                json.BeginObject();
                json.Field("name", child.name);
                json.Field("pos", toPiece.MultiplyPoint3x4(child.position));
                json.EndObject();
            }

            json.EndArray();

            Bounds? rendererBounds = null;
            foreach (Renderer renderer in prefab.GetComponentsInChildren<Renderer>(true))
            {
                if (!(renderer is MeshRenderer || renderer is SkinnedMeshRenderer) || !IsIncluded(renderer.transform, root, excluded))
                {
                    continue;
                }

                Bounds? local = renderer switch
                {
                    SkinnedMeshRenderer skinned => skinned.localBounds,
                    _ => renderer.GetComponent<MeshFilter>()?.sharedMesh?.bounds,
                };
                if (local.HasValue)
                {
                    rendererBounds = Encapsulate(rendererBounds, TransformBounds(local.Value, toPiece * renderer.transform.localToWorldMatrix));
                }
            }

            json.Key("renderer_bounds");
            WriteBounds(json, rendererBounds);

            Bounds? colliderBounds = null;
            json.Key("colliders");
            json.BeginArray();
            foreach (Collider collider in prefab.GetComponentsInChildren<Collider>(true))
            {
                if (collider.isTrigger || !collider.enabled || !IsIncluded(collider.transform, root, excluded) || !IsShapeCollider(collider, root))
                {
                    continue;
                }

                Matrix4x4 matrix = toPiece * collider.transform.localToWorldMatrix;
                Vector3 scale = matrix.lossyScale;
                json.BeginObject();
                json.Field("path", PathOf(collider.transform, root));
                switch (collider)
                {
                    case BoxCollider box:
                        json.Field("type", "box");
                        json.Field("center", matrix.MultiplyPoint3x4(box.center));
                        json.Field("size", Vector3.Scale(box.size, Abs(scale)));
                        json.Field("rotation_euler", matrix.rotation.eulerAngles);
                        colliderBounds = Encapsulate(colliderBounds, TransformBounds(new Bounds(box.center, box.size), matrix));
                        break;
                    case MeshCollider mesh when mesh.sharedMesh != null:
                        json.Field("type", "mesh");
                        json.Field("mesh", mesh.sharedMesh.name);
                        json.Field("convex", mesh.convex);
                        Bounds meshBounds = TransformBounds(mesh.sharedMesh.bounds, matrix);
                        json.Key("bounds");
                        WriteBounds(json, meshBounds);
                        colliderBounds = Encapsulate(colliderBounds, meshBounds);
                        break;
                    case SphereCollider sphere:
                        json.Field("type", "sphere");
                        json.Field("center", matrix.MultiplyPoint3x4(sphere.center));
                        json.Field("radius", sphere.radius * MaxAbs(scale));
                        colliderBounds = Encapsulate(colliderBounds, TransformBounds(new Bounds(sphere.center, Vector3.one * sphere.radius * 2f), matrix));
                        break;
                    case CapsuleCollider capsule:
                        json.Field("type", "capsule");
                        json.Field("center", matrix.MultiplyPoint3x4(capsule.center));
                        json.Field("radius", capsule.radius);
                        json.Field("height", capsule.height);
                        json.Field("direction", capsule.direction);
                        json.Field("rotation_euler", matrix.rotation.eulerAngles);
                        json.Field("scale", scale);
                        Vector3 capsuleSize = Vector3.one * capsule.radius * 2f;
                        capsuleSize[capsule.direction] = Mathf.Max(capsule.height, capsule.radius * 2f);
                        colliderBounds = Encapsulate(colliderBounds, TransformBounds(new Bounds(capsule.center, capsuleSize), matrix));
                        break;
                    default:
                        json.Field("type", collider.GetType().Name);
                        break;
                }

                json.EndObject();
            }

            json.EndArray();
            json.Key("collider_bounds");
            WriteBounds(json, colliderBounds);

            json.Key("wear");
            if (wear == null)
            {
                json.Null();
            }
            else
            {
                json.BeginObject();
                json.Field("material", wear.m_materialType.ToString());
                json.Field("health", wear.m_health);
                json.Field("supports", wear.m_supports);
                json.Field("min_tool_tier", wear.m_minToolTier);
                json.Field("burnable", wear.m_burnable);
                json.Field("ash_damage_immune", wear.m_ashDamageImmune);
                json.Field("ash_damage_resist", wear.m_ashDamageResist);
                json.Field("no_roof_wear", wear.m_noRoofWear);
                json.Field("no_support_wear", wear.m_noSupportWear);
                json.Key("damage_modifiers");
                WriteDamageModifiers(json, wear.m_damages);
                json.EndObject();
            }

            CraftingStation? station = piece.m_craftingStation;
            json.Key("crafting_station");
            if (station == null)
            {
                json.Null();
            }
            else
            {
                json.BeginObject();
                json.Field("prefab", station.gameObject.name);
                json.Field("name", Localize(station.m_name));
                json.Field("build_range_m", station.m_rangeBuild);
                json.Field("extra_range_per_level_m", station.m_extraRangePerLevel);
                json.EndObject();
            }

            json.Key("resources");
            json.BeginArray();
            foreach (Piece.Requirement requirement in piece.m_resources ?? Array.Empty<Piece.Requirement>())
            {
                if (requirement?.m_resItem == null)
                {
                    continue;
                }

                json.BeginObject();
                json.Field("item", requirement.m_resItem.gameObject.name);
                json.Field("name", Localize(requirement.m_resItem.m_itemData?.m_shared?.m_name));
                json.Field("amount", requirement.m_amount);
                json.Field("recover", requirement.m_recover);
                json.EndObject();
            }

            json.EndArray();

            json.Key("comfort");
            if (piece.m_comfort == 0 && piece.m_comfortGroup == Piece.ComfortGroup.None)
            {
                json.Null();
            }
            else
            {
                json.BeginObject();
                json.Field("value", piece.m_comfort);
                json.Field("group", piece.m_comfortGroup.ToString());
                json.EndObject();
            }

            CraftingStation? ownStation = prefab.GetComponent<CraftingStation>();
            json.Key("is_crafting_station");
            if (ownStation == null)
            {
                json.Null();
            }
            else
            {
                json.BeginObject();
                json.Field("name", Localize(ownStation.m_name));
                json.Field("build_range_m", ownStation.m_rangeBuild);
                json.Field("requires_roof", ownStation.m_craftRequireRoof);
                json.Field("requires_fire", ownStation.m_craftRequireFire);
                json.EndObject();
            }

            StationExtension? extension = prefab.GetComponent<StationExtension>();
            json.Key("station_extension");
            if (extension == null || extension.m_craftingStation == null)
            {
                json.Null();
            }
            else
            {
                json.BeginObject();
                json.Field("station", extension.m_craftingStation.gameObject.name);
                json.Field("max_station_distance_m", extension.m_maxStationDistance);
                json.EndObject();
            }

            json.Key("effect_areas");
            json.BeginArray();
            foreach (EffectArea area in prefab.GetComponentsInChildren<EffectArea>(true))
            {
                Matrix4x4 matrix = toPiece * area.transform.localToWorldMatrix;
                json.BeginObject();
                json.Field("path", PathOf(area.transform, root));
                json.Key("types");
                json.BeginArray();
                foreach (EffectArea.Type flag in Enum.GetValues(typeof(EffectArea.Type)))
                {
                    if (flag != EffectArea.Type.None && (area.m_type & flag) == flag)
                    {
                        json.Value(flag.ToString());
                    }
                }

                json.EndArray();
                json.Field("status_effect", string.IsNullOrEmpty(area.m_statusEffect) ? null : area.m_statusEffect);
                json.Field("player_only", area.m_playerOnly);
                json.Field("active_in_prefab", IsIncluded(area.transform, root, new HashSet<Transform>()) && area.enabled);
                switch (area.GetComponent<Collider>())
                {
                    case SphereCollider sphere:
                        json.Field("shape", "sphere");
                        json.Field("center", matrix.MultiplyPoint3x4(sphere.center));
                        json.Field("radius", sphere.radius * MaxAbs(matrix.lossyScale));
                        break;
                    case BoxCollider box:
                        json.Field("shape", "box");
                        json.Field("center", matrix.MultiplyPoint3x4(box.center));
                        json.Field("size", Vector3.Scale(box.size, Abs(matrix.lossyScale)));
                        json.Field("rotation_euler", matrix.rotation.eulerAngles);
                        break;
                    case Collider other:
                        json.Field("shape", other.GetType().Name);
                        break;
                    default:
                        json.Field("shape", null);
                        break;
                }

                json.EndObject();
            }

            json.EndArray();

            json.Key("placement");
            json.BeginObject();
            json.Field("ground_piece", piece.m_groundPiece);
            json.Field("ground_only", piece.m_groundOnly);
            json.Field("cultivated_ground_only", piece.m_cultivatedGroundOnly);
            json.Field("vegetation_ground_only", piece.m_vegetationGroundOnly);
            json.Field("water_piece", piece.m_waterPiece);
            json.Field("no_in_water", piece.m_noInWater);
            json.Field("not_on_wood", piece.m_notOnWood);
            json.Field("not_on_tilting_surface", piece.m_notOnTiltingSurface);
            json.Field("not_on_floor", piece.m_notOnFloor);
            json.Field("in_ceiling_only", piece.m_inCeilingOnly);
            json.Field("only_in_teleport_area", piece.m_onlyInTeleportArea);
            json.Field("allowed_in_dungeons", piece.m_allowedInDungeons);
            json.Field("clip_ground", piece.m_clipGround);
            json.Field("clip_everything", piece.m_clipEverything);
            json.Field("no_clipping", piece.m_noClipping);
            json.Field("allow_rotated_overlap", piece.m_allowRotatedOverlap);
            json.Field("can_rotate", piece.m_canRotate);
            json.Field("random_init_rotation", piece.m_randomInitBuildRotation);
            json.Field("can_be_removed", piece.m_canBeRemoved);
            json.Field("space_requirement_m", piece.m_spaceRequirement);
            json.Field("block_radius_m", piece.m_blockRadius);
            json.Field("extra_placement_distance", piece.m_extraPlacementDistance);
            json.Field("must_connect_to", piece.m_mustConnectTo != null ? piece.m_mustConnectTo.gameObject.name : null);
            json.Field("only_in_biome", piece.m_onlyInBiome == Heightmap.Biome.None ? null : piece.m_onlyInBiome.ToString());
            json.Field("dlc", string.IsNullOrEmpty(piece.m_dlc) ? null : piece.m_dlc);
            json.Field("is_upgrade", piece.m_isUpgrade);
            json.Field("repair_piece", piece.m_repairPiece);
            json.Field("remove_piece", piece.m_removePiece);
            json.EndObject();

            json.Key("components");
            json.BeginArray();
            foreach (string component in prefab.GetComponents<MonoBehaviour>().Where(c => c != null).Select(c => c.GetType().Name).Distinct())
            {
                json.Value(component);
            }

            json.EndArray();
            json.EndObject();
        }

        private static HashSet<Transform> ExcludedRoots(GameObject prefab, WearNTear? wear)
        {
            HashSet<Transform> excluded = new();
            if (wear != null)
            {
                foreach (GameObject? state in new[] { wear.m_worn, wear.m_broken, wear.m_wet })
                {
                    if (state != null && (wear.m_new == null || state != wear.m_new))
                    {
                        excluded.Add(state.transform);
                    }
                }
            }

            foreach (LODGroup group in prefab.GetComponentsInChildren<LODGroup>(true))
            {
                LOD[] lods = group.GetLODs();
                for (int i = 1; i < lods.Length; i++)
                {
                    foreach (Renderer renderer in lods[i].renderers)
                    {
                        if (renderer != null && !lods[0].renderers.Contains(renderer))
                        {
                            excluded.Add(renderer.transform);
                        }
                    }
                }
            }

            return excluded;
        }

        /// <summary>
        /// False for colliders that are not part of the placed piece's shape:
        /// an EffectArea's collider (for example the artisan table's 40 m PlayerBase capsule; areas are
        /// exported in effect_areas), and colliders under an item's "equipoffset" (the model held in the
        /// hand when the item is equipped; the Serving Tray's is 50 m below the piece).
        /// </summary>
        private static bool IsShapeCollider(Collider collider, Transform root)
        {
            if (collider.GetComponent<EffectArea>() != null)
            {
                return false;
            }

            for (Transform? current = collider.transform; current != null && current != root; current = current.parent)
            {
                if (current.name == "equipoffset")
                {
                    return false;
                }
            }

            return true;
        }

        private static bool IsIncluded(Transform transform, Transform root, HashSet<Transform> excluded)
        {
            for (Transform? current = transform; current != null; current = current.parent)
            {
                if (current == root)
                {
                    return true;
                }

                if (excluded.Contains(current) || !current.gameObject.activeSelf)
                {
                    return false;
                }
            }

            return true;
        }

        private static string PathOf(Transform transform, Transform root)
        {
            List<string> names = new();
            for (Transform? current = transform; current != null && current != root; current = current.parent)
            {
                names.Add(current.name);
            }

            names.Reverse();
            return string.Join("/", names);
        }

        private static Bounds TransformBounds(Bounds bounds, Matrix4x4 matrix)
        {
            Vector3 min = bounds.min;
            Vector3 max = bounds.max;
            Bounds result = new(matrix.MultiplyPoint3x4(min), Vector3.zero);
            for (int i = 1; i < 8; i++)
            {
                Vector3 corner = new((i & 1) != 0 ? max.x : min.x, (i & 2) != 0 ? max.y : min.y, (i & 4) != 0 ? max.z : min.z);
                result.Encapsulate(matrix.MultiplyPoint3x4(corner));
            }

            return result;
        }

        private static Bounds Encapsulate(Bounds? current, Bounds next)
        {
            if (!current.HasValue)
            {
                return next;
            }

            Bounds result = current.Value;
            result.Encapsulate(next);
            return result;
        }

        private static Vector3 Abs(Vector3 value) => new(Mathf.Abs(value.x), Mathf.Abs(value.y), Mathf.Abs(value.z));

        private static float MaxAbs(Vector3 value) => Mathf.Max(Mathf.Abs(value.x), Mathf.Max(Mathf.Abs(value.y), Mathf.Abs(value.z)));

        private static void WriteBounds(JsonWriter json, Bounds? bounds)
        {
            if (!bounds.HasValue)
            {
                json.Null();
                return;
            }

            json.BeginObject();
            json.Field("min", bounds.Value.min);
            json.Field("max", bounds.Value.max);
            json.Field("size", bounds.Value.size);
            json.EndObject();
        }

        private static void WriteMaterialSupport(JsonWriter json, WearNTear.MaterialType material)
        {
            json.BeginObject();
            if (MaterialPropertiesMethod == null)
            {
                json.EndObject();
                return;
            }

            GameObject probe = new("cli_piece_catalog_probe");
            probe.SetActive(false);
            try
            {
                WearNTear wear = probe.AddComponent<WearNTear>();
                wear.m_materialType = material;
                object[] values = { 0f, 0f, 0f, 0f };
                MaterialPropertiesMethod.Invoke(wear, values);
                json.Field("max_support", (float)values[0]);
                json.Field("min_support", (float)values[1]);
                json.Field("horizontal_loss", (float)values[2]);
                json.Field("vertical_loss", (float)values[3]);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(probe);
            }

            json.EndObject();
        }

        private static void WriteDamageModifiers(JsonWriter json, HitData.DamageModifiers modifiers)
        {
            json.BeginObject();
            foreach (FieldInfo field in typeof(HitData.DamageModifiers).GetFields(BindingFlags.Instance | BindingFlags.Public))
            {
                if (field.GetValue(modifiers) is HitData.DamageModifier value && value != HitData.DamageModifier.Normal)
                {
                    json.Field(field.Name.StartsWith("m_") ? field.Name.Substring(2) : field.Name, value.ToString());
                }
            }

            json.EndObject();
        }

        private static string? Localize(string? token)
        {
            return string.IsNullOrEmpty(token) ? null : Localization.instance.Localize(token);
        }

        private sealed class JsonWriter
        {
            private readonly StringBuilder _sb = new();
            private readonly Stack<bool> _first = new();
            private bool _afterKey;

            public void BeginObject() { Prefix(); _sb.Append('{'); _first.Push(true); }

            public void EndObject() { _first.Pop(); _sb.Append('}'); }

            public void BeginArray() { Prefix(); _sb.Append('['); _first.Push(true); }

            public void EndArray() { _first.Pop(); _sb.Append(']'); }

            public void Key(string key)
            {
                Prefix();
                AppendString(key);
                _sb.Append(':');
                _afterKey = true;
            }

            public void Null() { Prefix(); _sb.Append("null"); }

            public void Value(string? value)
            {
                Prefix();
                if (value == null)
                {
                    _sb.Append("null");
                }
                else
                {
                    AppendString(value);
                }
            }

            public void Field(string key, string? value) { Key(key); Value(value); }

            public void Field(string key, bool value) { Key(key); Prefix(); _sb.Append(value ? "true" : "false"); }

            public void Field(string key, int value) { Key(key); Prefix(); _sb.Append(value.ToString(CultureInfo.InvariantCulture)); }

            public void Field(string key, float value) { Key(key); Prefix(); AppendFloat(value); }

            public void Field(string key, Vector3 value)
            {
                Key(key);
                Prefix();
                _sb.Append('[');
                AppendFloat(value.x);
                _sb.Append(',');
                AppendFloat(value.y);
                _sb.Append(',');
                AppendFloat(value.z);
                _sb.Append(']');
            }

            public override string ToString() => _sb.ToString();

            private void Prefix()
            {
                if (_afterKey)
                {
                    _afterKey = false;
                    return;
                }

                if (_first.Count == 0)
                {
                    return;
                }

                if (_first.Peek())
                {
                    _first.Pop();
                    _first.Push(false);
                }
                else
                {
                    _sb.Append(',');
                }
            }

            private void AppendFloat(float value)
            {
                float rounded = (float)Math.Round(value, 4);
                _sb.Append(float.IsNaN(rounded) || float.IsInfinity(rounded) ? "null" : rounded.ToString("0.####", CultureInfo.InvariantCulture));
            }

            private void AppendString(string value)
            {
                _sb.Append('"');
                foreach (char c in value)
                {
                    switch (c)
                    {
                        case '"': _sb.Append("\\\""); break;
                        case '\\': _sb.Append("\\\\"); break;
                        case '\n': _sb.Append("\\n"); break;
                        case '\r': _sb.Append("\\r"); break;
                        case '\t': _sb.Append("\\t"); break;
                        default:
                            if (c < 0x20)
                            {
                                _sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                            }
                            else
                            {
                                _sb.Append(c);
                            }

                            break;
                    }
                }

                _sb.Append('"');
            }
        }
    }
}
