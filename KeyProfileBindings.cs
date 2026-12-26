using System.Text.RegularExpressions;

namespace McProfileStudio;

public static class KeyProfileBindings
{
    public static bool TryGet(KeyProfile? profile, KeyBindingItem target, out string value)
    {
        value = "";
        if (profile == null) return false;
        if (profile.ModBindings.TryGetValue(target.ModId, out var bindings) && bindings.TryGetValue(target.OptionKey, out value!)) return true;
        // Mod ownership can change between loaders; only use a global option key when its saved value is unambiguous.
        var exactValues = profile.ModBindings.Values.Where(group => group.ContainsKey(target.OptionKey)).Select(group => group[target.OptionKey]).Distinct(StringComparer.Ordinal).ToList();
        if (exactValues.Count == 1) { value = exactValues[0]; return true; }
        if (exactValues.Count > 1) return false;
        var english = Normalize(target.FunctionEnglish); var chinese = Normalize(target.FunctionChinese);
        var semanticValues = profile.SemanticBindings.Where(saved => Normalize(saved.ModId) == Normalize(target.ModId)
            && ((english.Length > 0 && Normalize(saved.FunctionEnglish) == english) || (chinese.Length > 0 && Normalize(saved.FunctionChinese) == chinese)))
            .Select(saved => saved.Value).Distinct(StringComparer.Ordinal).ToList();
        if (semanticValues.Count != 1) return false;
        value = semanticValues[0]; return true;
    }

    public static KeyProfile Merge(KeyProfile? saved, IEnumerable<KeyBindingItem> visibleKeys)
    {
        var result = new KeyProfile
        {
            ModBindings = (saved?.ModBindings ?? []).ToDictionary(pair => pair.Key, pair => new Dictionary<string, string>(pair.Value, StringComparer.Ordinal), StringComparer.OrdinalIgnoreCase),
            ConflictExcluded = new HashSet<string>(saved?.ConflictExcluded ?? [], StringComparer.Ordinal),
            SemanticBindings = (saved?.SemanticBindings ?? []).Select(item => new KeyBindingSnapshot { ModId = item.ModId, OptionKey = item.OptionKey, FunctionEnglish = item.FunctionEnglish, FunctionChinese = item.FunctionChinese, Value = item.Value }).ToList()
        };
        foreach (var key in visibleKeys)
        {
            // Replace only the visible function; missing mods retain their bindings for future packs.
            foreach (var group in result.ModBindings.Values) group.Remove(key.OptionKey);
            result.SemanticBindings.RemoveAll(item => item.OptionKey == key.OptionKey);
            if (key.CountsAsConflict) result.ConflictExcluded.Remove(key.OptionKey); else result.ConflictExcluded.Add(key.OptionKey);
            if (!key.Remember) continue;
            if (!result.ModBindings.TryGetValue(key.ModId, out var groupBindings)) result.ModBindings[key.ModId] = groupBindings = new(StringComparer.Ordinal);
            groupBindings[key.OptionKey] = key.Value;
            result.SemanticBindings.Add(new KeyBindingSnapshot { ModId = key.ModId, OptionKey = key.OptionKey, FunctionEnglish = key.FunctionEnglish, FunctionChinese = key.FunctionChinese, Value = key.Value });
        }
        foreach (var id in result.ModBindings.Where(pair => pair.Value.Count == 0).Select(pair => pair.Key).ToList()) result.ModBindings.Remove(id);
        return result;
    }

    private static string Normalize(string? text) => Regex.Replace((text ?? "").ToLowerInvariant(), @"[^\p{L}\p{N}]", "");
}
