using Godot;
using System;
using System.Collections.Generic;

namespace StoryGraphKit;

// These wrappers own a temporary native reference. Release it on the owner
// thread, while the source object is still in use.
internal static class StoryNativeValues
{
    public static IEnumerable<(string Name, long Usage)> Properties(GodotObject owner)
    {
        using var properties = (Godot.Collections.Array)owner.GetPropertyList();
        foreach (var value in properties)
        {
            using var entry = value;
            using var property = entry.AsGodotDictionary();
            using var name = property["name"];
            using var usage = property["usage"];
            yield return (name.AsString(), usage.AsInt64());
        }
    }

    public static IEnumerable<string> StoredNames(Resource resource)
    {
        foreach (var (name, usage) in Properties(resource))
            if ((usage & (long)PropertyUsageFlags.Storage) != 0 && name != "script")
                yield return name;
    }

    public static IEnumerable<Variant> Items(Variant value)
    {
        using var array = value.AsGodotArray();
        foreach (var entry in array)
        {
            using var item = entry;
            yield return item;
        }
    }

    public static void VisitOrderedDictionary(Variant value, Action<Variant, Variant> visit)
    {
        foreach (var (key, item) in OrderedPairs(value)) visit(key, item);
    }

    internal static IEnumerable<(Variant Key, Variant Value)> OrderedPairs(Variant value)
    {
        using var dictionary = value.AsGodotDictionary();
        using var keys = (Godot.Collections.Array)dictionary.Keys;
        var ordered = new List<(string Text, int Index)>(keys.Count);
        for (int i = 0; i < keys.Count; i++)
        {
            using var key = keys[i];
            ordered.Add((key.ToString(), i));
        }
        ordered.Sort((a, b) => {
            int result = StringComparer.Ordinal.Compare(a.Text, b.Text);
            return result != 0 ? result : a.Index.CompareTo(b.Index);
        });
        foreach (var (_, index) in ordered)
        {
            using var key = keys[index];
            using var item = dictionary[key];
            yield return (key, item);
        }
    }
}
