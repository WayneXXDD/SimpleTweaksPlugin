using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace SimpleTweaksPlugin;

internal static class FirstRunSettings {
    internal const string Official = "SimpleTweaksPlugin";

    // 1.15.0.12 removed the obsolete enable flag but kept the per-tweak JSON.
    // Recover once, only from an explicit prior choice. The local style settings always win.
    internal static bool RestoreLegacyFade(SimpleTweaksPluginConfig settings, DirectoryInfo directory) {
        if (settings.LegacyFadeChecked) return false;
        settings.LegacyFadeChecked = true;
        const string key = "UiAdjustments@FadeUnavailableActions";
        if (settings.EnabledTweaks.Contains(key) || settings.HiddenTweaks.Contains(key) ||
            directory.Name != "WayneSimpleTweaks" || directory.Parent is not { } parent) return true;

        try {
            var style = new FileInfo(Path.Combine(directory.FullName, key + ".json"));
            var source = new FileInfo(Path.Combine(parent.FullName, Official + ".json"));
            if (!style.Exists || !source.Exists || style.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
                source.Attributes.HasFlag(FileAttributes.ReparsePoint) || directory.Attributes.HasFlag(FileAttributes.ReparsePoint)) return true;
            var previous = JObject.Parse(File.ReadAllText(source.FullName));
            if (previous["HiddenTweaks"] is not (null or JArray)) return true;
            var savedStyle = JObject.Parse(File.ReadAllText(style.FullName));
            if (savedStyle["FadePercentage"]?.Type != JTokenType.Integer) return true;
            if (savedStyle.ToObject<Tweaks.UiAdjustment.FadeUnavailableActions.Config>() == null) return true;
            static bool Listed(JToken? list) => list is JArray entries && entries.Any(e => e.Type == JTokenType.String && e.Value<string>() == key);
            if (Listed(previous["EnabledTweaks"]) && !Listed(previous["HiddenTweaks"])) {
                settings.EnabledTweaks.Add(key);
            }
        } catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) {
            SimpleLog.Warning("Could not read the previous Fade preference. It can be enabled manually.");
        }
        return true;
    }

    // Use only on the first start of the independent repository build.
    // The official configuration is read-only. Do not inherit executable providers or signature caches.
    internal static SimpleTweaksPluginConfig? Import(FileInfo ownFile, DirectoryInfo ownDirectory) {
        if (ownFile.Name != "WayneSimpleTweaks.json" || ownDirectory.Name != "WayneSimpleTweaks" ||
            ownFile.Directory is not { } parent || File.Exists(ownFile.FullName)) return null;

        var sourceFile = new FileInfo(Path.Combine(parent.FullName, Official + ".json"));
        if (!sourceFile.Exists || sourceFile.Attributes.HasFlag(FileAttributes.ReparsePoint)) return null;
        using var input = sourceFile.OpenText();
        using var reader = new JsonTextReader(input);
        var settings = JsonSerializer.Create(new JsonSerializerSettings {
            TypeNameHandling = TypeNameHandling.None,
            CheckAdditionalContent = true,
        }).Deserialize<SimpleTweaksPluginConfig>(reader) ?? throw new InvalidDataException("Empty Simple Tweaks configuration.");
        settings.CustomProviders = null;
        settings.CustomTweakProviders.Clear();

        var source = new DirectoryInfo(Path.Combine(parent.FullName, Official));
        if (!source.Exists || source.Attributes.HasFlag(FileAttributes.ReparsePoint)) return settings;
        ownDirectory.Create();
        ownDirectory.Refresh();
        if (ownDirectory.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("Refusing to import into a linked settings directory.");

        foreach (var file in source.EnumerateFiles("*.json", SearchOption.TopDirectoryOnly)) {
            if (file.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
                file.Name.Equals("sigCache.json", StringComparison.OrdinalIgnoreCase) ||
                file.Name.Equals("csSigCache.json", StringComparison.OrdinalIgnoreCase)) continue;
            var target = Path.Combine(ownDirectory.FullName, file.Name);
            if (!File.Exists(target)) file.CopyTo(target, overwrite: false);
        }
        return settings;
    }
}
