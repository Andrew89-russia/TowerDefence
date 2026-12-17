using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using EFT;
using HarmonyLib;

namespace TowerDefence;

// Experimental: remove only the initial location loot payload.
// Does not patch the server or the inventory / item creation systems.
[HarmonyPatch]
public static class RaidLootPatch
{
    private const BindingFlags InstanceFlags = BindingFlags.Instance |
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    private static MethodInfo? FindCreate()
    {
        var matches = typeof(LocalGame)
            .GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            .Where(m => m.Name == "Create" &&
                m.GetParameters().Count(p => IsRaidSettings(p.ParameterType)) == 1)
            .ToArray();

        return matches.Length == 1 ? matches[0] : null;
    }

    private static bool IsRaidSettings(Type type)
    {
        if (type.IsByRef)
            type = type.GetElementType()!;

        return type.Name == "LocalRaidSettings";
    }

    // Do not break the existing Harmony patches if this EFT version differs.
    private static bool Prepare()
    {
        bool found = FindCreate() != null;
        Log(found ? "HOOK_READY: LocalGame.Create" : "HOOK_UNAVAILABLE: LocalGame.Create");
        return found;
    }

    private static MethodBase TargetMethod() => FindCreate()!;

    [HarmonyPrefix]
    private static void Prefix(MethodBase __originalMethod, object[] __args)
    {
        // Current may survive a raid. IsLaunching is also required, so normal
        // raids are not modified even when the previous TD selection remains.
        var session = GameSession.Current;
        if (!RaidLauncher.IsLaunching || session == null || session.EnableRandomLoot)
            return;

        if (session.LocationId != "customs")
            return;

        try
        {
            var parameters = __originalMethod.GetParameters();
            int index = Array.FindIndex(parameters, p => IsRaidSettings(p.ParameterType));
            if (index < 0 || __args[index] == null)
            {
                Log("SKIP: LocalRaidSettings argument missing.");
                return;
            }

            object settings = __args[index];
            var locationIdMember = FindMember(settings.GetType(), "location");
            if (locationIdMember == null ||
                !(Read(locationIdMember, settings) is string id) ||
                !string.Equals(id, "bigmap", StringComparison.OrdinalIgnoreCase))
            {
                Log("SKIP: raid location is not confirmed as bigmap.");
                return;
            }

            var selected = FindMember(settings.GetType(), "selectedLocation");
            if (selected == null || !CanWrite(selected))
            {
                Log("SKIP: selectedLocation is missing or not writable.");
                return;
            }

            object? location = Read(selected, settings);
            if (location == null)
            {
                Log("SKIP: selectedLocation is null.");
                return;
            }

            var loot = FindMember(location.GetType(), "Loot");
            if (loot == null || !CanWrite(loot))
            {
                Log("LOOT_MEMBER_UNAVAILABLE: " + location.GetType().FullName);
                Log("MEMBERS: " + DescribeMembers(location.GetType()));
                return;
            }

            object? original = Read(loot, location);
            if (original == null)
            {
                Log("LOOT_NULL: No collection to replace.");
                return;
            }

            // Accept only familiar array/list shapes. Never mutate the source
            // collection or attempt to clear an unknown object in place.
            if (!TryCreateEmpty(original, out object? empty, out int before) ||
                empty == null || !MemberType(loot).IsInstanceOfType(empty))
            {
                Log("LOOT_TYPE_UNSUPPORTED: " + original.GetType().FullName);
                DumpLootLayout(original);
                return;
            }

            // Shallow copy of location data: only the Loot member is replaced.
            // All other location metadata is preserved, and a potentially
            // shared location object / collection is not changed in place.
            var cloneMethod = typeof(object).GetMethod("MemberwiseClone",
                BindingFlags.Instance | BindingFlags.NonPublic);
            object? copy = cloneMethod?.Invoke(location, null);
            if (copy == null)
            {
                Log("SKIP: Cannot clone location data.");
                return;
            }

            Write(loot, copy, empty);
            if (!(Read(loot, copy) is ICollection result) || result.Count != 0)
            {
                Log("SKIP: Empty collection verification failed.");
                return;
            }

            // This LocalRaidSettings is created for the current raid by EFT.
            // Preserve all other fields and keep the original location intact.
            Write(selected, settings, copy);
            __args[index] = settings;
            object? assignedLocation = Read(selected, settings);
            if (assignedLocation == null ||
                !(Read(loot, assignedLocation) is ICollection assignedLoot) ||
                assignedLoot.Count != 0)
            {
                Log("SKIP: assigned location loot verification failed.");
                return;
            }
            Log("LOOT_PAYLOAD_CLEARED: " + before + " -> 0; map=" + id);
        }
        catch (Exception ex)
        {
            Log("ERROR: " + ex);
        }
    }

    // Diagnostic only: describe the unknown wrapper without changing it.
    // Do not call arbitrary property getters or enumerate item contents.
    private static void DumpLootLayout(object original)
    {
        for (Type? type = original.GetType(); type != null && type != typeof(object); type = type.BaseType)
        {
            foreach (var field in type.GetFields(InstanceFlags))
            {
                string count = "";
                try
                {
                    object? value = field.GetValue(original);
                    if (value is Array array)
                        count = "; count=" + array.Length;
                    else if (value is ICollection collection)
                        count = "; count=" + collection.Count;
                    else if (value == null)
                        count = "; null";
                }
                catch (Exception ex)
                {
                    count = "; read-error=" + ex.GetType().Name;
                }
                Log("LOOT_LAYOUT: field " + type.FullName + "." + field.Name +
                    "; type=" + field.FieldType.FullName +
                    "; writable=" + CanWrite(field) + count);
            }
            foreach (var property in type.GetProperties(InstanceFlags))
            {
                if (property.GetIndexParameters().Length != 0)
                    continue;
                Log("LOOT_LAYOUT: property " + type.FullName + "." + property.Name +
                    "; type=" + property.PropertyType.FullName +
                    "; writable=" + CanWrite(property));
            }
        }
    }

    private static bool TryCreateEmpty(object original, out object? empty, out int count)
    {
        empty = null;
        count = 0;
        if (original is Array array && array.Rank == 1)
        {
            count = array.Length;
            empty = Array.CreateInstance(array.GetType().GetElementType()!, 0);
            return true;
        }

        if (original is IList list)
        {
            Type type = original.GetType();
            // EFT 40743 uses JsonType.LootData, a subclass of List<JsonLootItem>.
            // Preserve its exact runtime type; do not edit the source list or
            // private List<T> fields. The diagnostic confirmed this hierarchy.
            if (type.FullName == "JsonType.LootData")
            {
                Type? baseType = type.BaseType;
                if (baseType == null || !baseType.IsGenericType ||
                    baseType.GetGenericTypeDefinition() != typeof(System.Collections.Generic.List<>) ||
                    baseType.GetGenericArguments()[0].FullName != "JsonType.JsonLootItem")
                {
                    Log("SKIP: unexpected LootData base type.");
                    return false;
                }

                count = list.Count;
                try
                {
                    object? candidate = Activator.CreateInstance(type, true);
                    if (candidate is IList candidateList &&
                        !ReferenceEquals(candidate, original) &&
                        candidate.GetType() == type && candidateList.Count == 0)
                    {
                        empty = candidate;
                        Log("LOOTDATA_READY: source count=" + count);
                        return true;
                    }
                    Log("SKIP: LootData constructor did not produce an empty list.");
                }
                catch (Exception ex)
                {
                    Log("LOOTDATA_CONSTRUCTOR_ERROR: " + ex);
                }
                return false;
            }

            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(System.Collections.Generic.List<>))
            {
                count = list.Count;
                empty = Activator.CreateInstance(type);
                return true;
            }
            if (type == typeof(ArrayList))
            {
                count = list.Count;
                empty = new ArrayList();
                return true;
            }
        }
        return false;
    }

    private static MemberInfo? FindMember(Type type, string name)
    {
        for (Type? current = type; current != null; current = current.BaseType)
        {
            var field = current.GetField(name, InstanceFlags | BindingFlags.IgnoreCase);
            if (field != null)
                return field;
            var property = current.GetProperties(InstanceFlags).FirstOrDefault(p =>
                p.GetIndexParameters().Length == 0 && p.GetGetMethod(true) != null &&
                string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
            if (property != null)
                return property;
        }
        return null;
    }

    private static bool CanWrite(MemberInfo member) => member is FieldInfo field
        ? !field.IsInitOnly && !field.IsLiteral
        : ((PropertyInfo)member).GetSetMethod(true) != null;

    private static Type MemberType(MemberInfo member) => member is FieldInfo field
        ? field.FieldType : ((PropertyInfo)member).PropertyType;

    private static object? Read(MemberInfo member, object target) => member is FieldInfo field
        ? field.GetValue(target) : ((PropertyInfo)member).GetValue(target, null);

    private static void Write(MemberInfo member, object target, object value)
    {
        if (member is FieldInfo field)
            field.SetValue(target, value);
        else
            ((PropertyInfo)member).SetValue(target, value, null);
    }

    private static string DescribeMembers(Type type)
    {
        return string.Join(", ", type.GetMembers(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Where(m => m is FieldInfo || m is PropertyInfo)
            .Select(m => m.Name + ":" + MemberType(m).Name));
    }

    private static void Log(string message) =>
        TowerDefencePlugin.LogInfoStatic("[TD Loot] " + message);
}
