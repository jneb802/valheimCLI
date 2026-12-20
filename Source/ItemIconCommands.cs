using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;

namespace valheimCLI
{
    /// <summary>
    /// Exports item icon sprites as PNG files at their full sprite size, for video graphics such as a build-cost card.
    /// </summary>
    public static class ItemIconCommands
    {
        private static readonly Regex JsonItemPattern = new("\"item\"\\s*:\\s*\"([^\"]+)\"", RegexOptions.Compiled);

        internal static void Register()
        {
            _ = new Terminal.ConsoleCommand(
                "cli_item_icons",
                "Export item icons as PNG at full sprite size: cli_item_icons <outDir> <itemPrefab|file.json> [...] (a JSON file adds every \"item\" value in it)",
                (Terminal.ConsoleEvent)delegate(Terminal.ConsoleEventArgs args)
                {
                    if (args.Length < 3)
                    {
                        args.Context.AddString("Usage: cli_item_icons <outDir> <itemPrefab|file.json> [...]");
                        return;
                    }

                    Export(args[1], args.Args.Skip(2), args.Context.AddString);
                });
        }

        private static void Export(string outDir, IEnumerable<string> sources, Action<string> output)
        {
            if (ObjectDB.instance == null)
            {
                output("cli_item_icons failed: ObjectDB is not ready.");
                return;
            }

            List<string> items = new();
            foreach (string source in sources)
            {
                if (source.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                {
                    if (!File.Exists(source))
                    {
                        output($"cli_item_icons failed: {source} not found.");
                        return;
                    }

                    items.AddRange(JsonItemPattern.Matches(File.ReadAllText(source)).Cast<Match>().Select(match => match.Groups[1].Value));
                }
                else
                {
                    items.Add(source);
                }
            }

            Directory.CreateDirectory(outDir);
            int written = 0;
            foreach (string item in items.Distinct(StringComparer.Ordinal))
            {
                GameObject prefab = ObjectDB.instance.GetItemPrefab(item);
                ItemDrop? drop = prefab != null ? prefab.GetComponent<ItemDrop>() : null;
                Sprite[]? icons = drop?.m_itemData?.m_shared?.m_icons;
                if (icons == null || icons.Length == 0 || icons[0] == null)
                {
                    output($"missing {item}: no item or no icon");
                    continue;
                }

                Texture2D image = ReadSprite(icons[0]);
                string path = Path.Combine(outDir, item + ".png");
                File.WriteAllBytes(path, image.EncodeToPNG());
                output($"icon {item} {image.width}x{image.height} {path}");
                UnityEngine.Object.Destroy(image);
                written++;
            }

            output($"cli_item_icons wrote {written} icon(s) to {outDir}");
        }

        internal static Texture2D ReadSprite(Sprite sprite)
        {
            Texture2D source = sprite.texture;
            Rect rect = sprite.textureRect;
            RenderTexture target = RenderTexture.GetTemporary(source.width, source.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            RenderTexture previous = RenderTexture.active;
            try
            {
                Graphics.Blit(source, target);
                RenderTexture.active = target;
                Texture2D image = new((int)rect.width, (int)rect.height, TextureFormat.RGBA32, false);
                image.ReadPixels(rect, 0, 0);
                image.Apply();
                return image;
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
            }
        }
    }
}
