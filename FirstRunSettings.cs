using System;
using System.IO;
using Newtonsoft.Json;

namespace SimpleTweaksPlugin;

internal static class FirstRunSettings {
    internal const string Official = "SimpleTweaksPlugin";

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
