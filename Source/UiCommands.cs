using System;
using System.Globalization;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace valheimCLI
{
    internal static class UiCommands
    {
        public static bool TryExecute(string command, Action<string> output)
        {
            string[] parts = command.Split(new[] { ' ' }, 2);
            if (parts[0] == "cli_ui_text")
            {
                string filter = parts.Length == 2 ? parts[1] : string.Empty;
                foreach (TMP_Text label in Resources.FindObjectsOfTypeAll<TMP_Text>())
                {
                    if (label.gameObject.activeInHierarchy && label.text.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        output($"name={label.name} text={SingleLine(label.text)}");
                    }
                }
                foreach (Text label in Resources.FindObjectsOfTypeAll<Text>())
                {
                    if (label.gameObject.activeInHierarchy && label.text.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        output($"name={label.name} text={SingleLine(label.text)}");
                    }
                }
                output("OK: Active UI text listed");
                return true;
            }
            if (parts[0] == "cli_ui_tree")
            {
                if (parts.Length != 2 || string.IsNullOrWhiteSpace(parts[1]))
                {
                    output("ERROR: Usage: cli_ui_tree <object-name> [max-depth]");
                    return true;
                }
                string rootName = parts[1].Trim();
                int maxDepth = 6;
                int split = rootName.LastIndexOf(' ');
                if (split > 0 && int.TryParse(rootName.Substring(split + 1), out int depth))
                {
                    maxDepth = depth;
                    rootName = rootName.Substring(0, split);
                }
                RectTransform[] roots = Resources.FindObjectsOfTypeAll<RectTransform>()
                    .Where(rect => rect.gameObject.activeInHierarchy && rect.name == rootName).ToArray();
                foreach (RectTransform root in roots)
                {
                    WriteTree(root, 0, maxDepth, output);
                }
                output($"OK: {roots.Length} active UI roots named '{rootName}'");
                return true;
            }
            if (parts[0] == "cli_ui_type")
            {
                if (parts.Length != 2)
                {
                    output("ERROR: Usage: cli_ui_type <text>");
                    return true;
                }
                TMP_InputField[] fields = Resources.FindObjectsOfTypeAll<TMP_InputField>()
                    .Where(field => field.gameObject.activeInHierarchy && field.interactable).ToArray();
                GameObject? selected = UnityEngine.EventSystems.EventSystem.current?.currentSelectedGameObject;
                TMP_InputField? field = fields.FirstOrDefault(candidate => candidate.gameObject == selected)
                    ?? (fields.Length == 1 ? fields[0] : null);
                if (field == null)
                {
                    output($"ERROR: No focused text field, and {fields.Length} active text fields. Focus one first.");
                    return true;
                }
                field.text = parts[1];
                output($"OK: Typed into {field.name}: {SingleLine(field.text)}");
                return true;
            }
            if (parts[0] == "cli_map_click")
            {
                if (Minimap.instance == null || Minimap.instance.m_mode != Minimap.MapMode.Large)
                {
                    output("ERROR: Open the large map first.");
                    return true;
                }
                Vector3 point = new Vector3(Screen.width / 2f, Screen.height / 2f);
                if (parts.Length == 2)
                {
                    string[] xz = parts[1].Split(' ');
                    if (xz.Length != 2 || !float.TryParse(xz[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float worldX)
                        || !float.TryParse(xz[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float worldZ))
                    {
                        output("ERROR: Usage: cli_map_click [worldX worldZ] (default: the screen centre)");
                        return true;
                    }
                    // Inverse of Minimap.ScreenToWorldPoint: world -> map texture point -> image rect -> screen.
                    Minimap map = Minimap.instance;
                    map.WorldToMapPoint(new Vector3(worldX, 0f, worldZ), out float mx, out float my);
                    Rect uv = map.m_mapImageLarge.uvRect;
                    RectTransform image = (RectTransform)map.m_mapImageLarge.transform;
                    Vector2 local = Rect.NormalizedToPoint(image.rect, new Vector2((mx - uv.xMin) / uv.width, (my - uv.yMin) / uv.height));
                    point = RectTransformUtility.WorldToScreenPoint(null, image.TransformPoint(local));
                }
                PointerOverride.Position = point;
                try { Minimap.instance.OnMapLeftClick(); }
                finally { PointerOverride.Position = null; }
                output(FormattableString.Invariant($"OK: Left click on the large map at screen ({point.x:F0},{point.y:F0})"));
                return true;
            }
            bool submit = parts[0] == "cli_ui_submit";
            if (!submit && parts[0] != "cli_ui_buttons" && parts[0] != "cli_ui_click")
            {
                return false;
            }

            Button[] buttons = Resources.FindObjectsOfTypeAll<Button>()
                .Where(button => button.gameObject.activeInHierarchy)
                .OrderBy(button => button.GetInstanceID()).ToArray();
            if (parts[0] == "cli_ui_buttons")
            {
                foreach (Button button in buttons)
                {
                    string text = string.Join(" | ", button.GetComponentsInChildren<TMP_Text>()
                        .Select(label => label.text).Concat(button.GetComponentsInChildren<Text>().Select(label => label.text)));
                    output($"id={button.GetInstanceID()} interactable={button.IsInteractable()} name={button.name} text={SingleLine(text)}");
                }
                output($"OK: {buttons.Length} active buttons");
                return true;
            }

            if (parts.Length != 2 || !int.TryParse(parts[1], out int id))
            {
                output($"ERROR: Usage: {parts[0]} <instance-id from cli_ui_buttons>");
                return true;
            }
            Button? target = buttons.SingleOrDefault(button => button.GetInstanceID() == id);
            if (target == null || !target.IsInteractable())
            {
                output("ERROR: Button is absent, inactive, or not interactable. Run cli_ui_buttons again.");
                return true;
            }
            string name = target.name;
            if (submit)
            {
                EventSystem events = EventSystem.current;
                if (events == null)
                {
                    output("ERROR: No active event system.");
                    return true;
                }
                bool handled = ExecuteEvents.Execute(target.gameObject, new BaseEventData(events), ExecuteEvents.submitHandler);
                output(handled ? $"OK: Submitted button {id} ({name})" : $"ERROR: No submit handler for {id} ({name})");
                return true;
            }
            target.onClick.Invoke();
            output($"OK: Invoked button {id} ({name})");
            return true;
        }

        // One line per node: active state, rect size and screen position, and the components that decide
        // what is drawn (text, image, button state). Inactive children are listed so hidden layers are visible.
        private static void WriteTree(Transform node, int depth, int maxDepth, Action<string> output)
        {
            string indent = new string(' ', depth * 2);
            string line = $"{indent}{node.name} active={node.gameObject.activeSelf}";
            if (node is RectTransform rect)
            {
                Vector3[] corners = new Vector3[4];
                rect.GetWorldCorners(corners);
                line += FormattableString.Invariant($" size={rect.rect.width:F0}x{rect.rect.height:F0} screen=({corners[0].x:F0},{corners[0].y:F0})-({corners[2].x:F0},{corners[2].y:F0})");
            }
            foreach (TMP_Text label in node.GetComponents<TMP_Text>())
            {
                line += FormattableString.Invariant($" tmp='{SingleLine(label.text)}' font={(label.font != null ? label.font.name : "none")} size={label.fontSize:F0} auto={label.enableAutoSizing} color={ColorText(label.color)} alpha={label.alpha:F2} enabled={label.enabled}");
            }
            foreach (Text label in node.GetComponents<Text>())
            {
                line += FormattableString.Invariant($" text='{SingleLine(label.text)}' size={label.fontSize} color={ColorText(label.color)} enabled={label.enabled}");
            }
            foreach (Image image in node.GetComponents<Image>())
            {
                line += $" image={(image.sprite != null ? image.sprite.name : "none")} color={ColorText(image.color)} enabled={image.enabled}";
            }
            foreach (Selectable selectable in node.GetComponents<Selectable>())
            {
                line += $" {selectable.GetType().Name} interactable={selectable.IsInteractable()} transition={selectable.transition}";
            }
            CanvasGroup group = node.GetComponent<CanvasGroup>();
            if (group != null)
            {
                line += FormattableString.Invariant($" canvasGroupAlpha={group.alpha:F2}");
            }
            output(line);
            if (depth >= maxDepth)
            {
                return;
            }
            foreach (Transform child in node)
            {
                WriteTree(child, depth + 1, maxDepth, output);
            }
        }

        private static string ColorText(Color color) =>
            FormattableString.Invariant($"{color.r:F2},{color.g:F2},{color.b:F2},{color.a:F2}");

        private static string SingleLine(string text)
        {
            return text.Replace("\\", "\\\\").Replace("\r", "\\r").Replace("\n", "\\n");
        }
    }

    // While a command simulates a click, ZInput.pointerPosition reports this point instead of the mouse.
    [HarmonyLib.HarmonyPatch(typeof(ZInput), nameof(ZInput.pointerPosition), HarmonyLib.MethodType.Getter)]
    internal static class PointerOverride
    {
        internal static Vector3? Position;

        private static void Postfix(ref Vector3 __result)
        {
            if (Position.HasValue) __result = Position.Value;
        }
    }
}
