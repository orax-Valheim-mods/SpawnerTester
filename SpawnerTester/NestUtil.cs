using System.Reflection;

namespace SpawnerTester;

// Finds Greydwarf nests and reads their spawn settings.
internal static class NestUtil
{
    internal const float SearchRadius = 100f;

    // The game's own private FindSpawnPoint overloads, so a point is exactly
    // the point the nest can use.
    private static MethodInfo s_findSpawnPoint;
    private static MethodInfo s_findSpawnPointVector;
    private static bool s_reflectionChecked;
    private static bool s_realSpawnSupported = true;

    // Set while the scan calls FindSpawnPoint itself. The patch that counts
    // real nest spawns must not count these scan points.
    internal static bool SuppressSpawnLog;

    // The last real FindSpawnPoint result. SpawnOne does not expose its point,
    // so the success log reads it from here.
    internal static Vector3 LastSpawnPoint;
    internal static bool LastSpawnBurning;

    internal static bool RealSpawnSupported => s_realSpawnSupported;

    // SpawnArea.GetInstances is private in the game assembly.
    private static readonly MethodInfo s_getInstances = typeof(SpawnArea).GetMethod(
        "GetInstances",
        BindingFlags.Instance | BindingFlags.NonPublic
    );

    internal static bool TryGetInstances(SpawnArea area, out int near, out int total)
    {
        near = 0;
        total = 0;

        if (!area || s_getInstances == null)
        {
            return false;
        }

        object[] counts = { 0, 0 };
        s_getInstances.Invoke(area, counts);
        near = (int)counts[0];
        total = (int)counts[1];
        return true;
    }

    // Mirrors the early-out checks of SpawnArea.SpawnOne, in the same order.
    internal static string DescribeSpawnFailure(SpawnArea area)
    {
        if (SpawnSystem.m_nospawn)
        {
            return "spawning is globally disabled (nospawn command)";
        }

        if (!TryGetInstances(area, out int near, out int total))
        {
            return "unknown reason (GetInstances lookup failed)";
        }

        if (near >= area.m_maxNear)
        {
            return "too many creatures nearby (" + near + "/" + area.m_maxNear + ")";
        }

        if (total >= area.m_maxTotal)
        {
            return "too many creatures in the area (" + total + "/" + area.m_maxTotal + ")";
        }

        if (area.m_prefabs == null || area.m_prefabs.Count == 0)
        {
            return "no prefab configured on the spawner";
        }

        return "no valid spawn point found (random or blocked)";
    }

    internal static bool TryFindSpawnPoint(SpawnArea nest, out Vector3 point)
    {
        point = default;
        if (!nest || !s_realSpawnSupported || !EnsureReflection())
        {
            return false;
        }

        object[] args = { GetSpawnPrefab(nest), null };
        bool previous = SuppressSpawnLog;
        SuppressSpawnLog = true;
        try
        {
            if (!(bool)s_findSpawnPoint.Invoke(nest, args))
            {
                return false;
            }
        }
        catch (Exception ex)
        {
            s_realSpawnSupported = false;
            Mod.Log?.LogWarning("SpawnArea.FindSpawnPoint failed: " + ex.Message);
            return false;
        }
        finally
        {
            SuppressSpawnLog = previous;
        }

        if (args[1] is Vector3 value)
        {
            point = value;
            return true;
        }

        return false;
    }

    // The vector overload is the rule the test uses for every grid point: the
    // vector is the nest origin offset by the grid cell, not a random point.
    internal static bool TryFindSpawnPoint(SpawnArea nest, Vector3 vector, out Vector3 point)
    {
        point = default;
        if (!nest)
        {
            return false;
        }

        if (!s_realSpawnSupported || !EnsureReflection() || s_findSpawnPointVector == null)
        {
            return FallbackFindSpawnPoint(nest, vector, out point);
        }

        object[] args = { GetSpawnPrefab(nest), null, vector };
        bool previous = SuppressSpawnLog;
        SuppressSpawnLog = true;
        try
        {
            if (!(bool)s_findSpawnPointVector.Invoke(nest, args))
            {
                return false;
            }
        }
        catch (Exception ex)
        {
            Mod.Log?.LogWarning("SpawnArea.FindSpawnPoint(vector) failed: " + ex.Message);
            return FallbackFindSpawnPoint(nest, vector, out point);
        }
        finally
        {
            SuppressSpawnLog = previous;
        }

        if (args[1] is Vector3 value)
        {
            point = value;
            return true;
        }

        return false;
    }

    // Exact copy of the vector overload body, used only if reflection fails.
    private static bool FallbackFindSpawnPoint(SpawnArea nest, Vector3 vector, out Vector3 point)
    {
        point = default;
        if (!ZoneSystem.instance || !ZoneSystem.instance.FindFloor(vector, out float height))
        {
            return false;
        }

        if (nest.m_onGroundOnly && ZoneSystem.instance.IsBlocked(vector))
        {
            return false;
        }

        point = new Vector3(vector.x, height + 0.1f, vector.z);
        return true;
    }

    private static bool EnsureReflection()
    {
        if (s_reflectionChecked)
        {
            return s_findSpawnPoint != null;
        }

        s_reflectionChecked = true;
        try
        {
            s_findSpawnPoint = typeof(SpawnArea).GetMethod(
                "FindSpawnPoint",
                BindingFlags.Instance | BindingFlags.NonPublic,
                null,
                new[] { typeof(GameObject), typeof(Vector3).MakeByRefType() },
                null
            );
            s_findSpawnPointVector = typeof(SpawnArea).GetMethod(
                "FindSpawnPoint",
                BindingFlags.Instance | BindingFlags.NonPublic,
                null,
                new[] { typeof(GameObject), typeof(Vector3).MakeByRefType(), typeof(Vector3), },
                null
            );
        }
        catch (Exception ex)
        {
            s_findSpawnPoint = null;
            s_findSpawnPointVector = null;
            Mod.Log?.LogWarning("SpawnArea.FindSpawnPoint lookup failed: " + ex.Message);
        }

        if (s_findSpawnPoint == null)
        {
            s_realSpawnSupported = false;
            Mod.Log?.LogWarning(
                "SpawnArea.FindSpawnPoint not found: the scan cannot take vanilla samples."
            );
        }
        else if (s_findSpawnPointVector == null)
        {
            Mod.Log?.LogInfo(
                "SpawnArea.FindSpawnPoint(vector) not found: using the exact vector rule (FindFloor + IsBlocked at the nest vector)."
            );
        }
        else
        {
            Mod.Log?.LogInfo(
                "SpawnArea.FindSpawnPoint(vector) found: the test uses the game's vector overload."
            );
        }

        return s_findSpawnPoint != null;
    }

    // Pass a real prefab of the nest. Today the method only reads its BaseAI,
    // but a real prefab keeps the call valid if that changes.
    private static GameObject GetSpawnPrefab(SpawnArea nest)
    {
        GameObject prefab = null;
        if (nest.m_prefabs != null)
        {
            foreach (SpawnArea.SpawnData data in nest.m_prefabs)
            {
                if (data != null && data.m_prefab)
                {
                    prefab = data.m_prefab;
                    break;
                }
            }
        }

        if (!prefab && ZNetScene.instance)
        {
            prefab = ZNetScene.instance.GetPrefab("Greydwarf");
        }

        return prefab ? prefab : nest.gameObject;
    }

    internal static SpawnArea FindNearest(Vector3 from)
    {
        var nests = FindAll(from);
        return nests.Count > 0 ? nests[0] : null;
    }

    internal static List<SpawnArea> FindAll(Vector3 from)
    {
        var list = new List<SpawnArea>();
        var areas = UnityEngine.Object.FindObjectsOfType<SpawnArea>();
        for (int i = 0; i < areas.Length; i++)
        {
            SpawnArea area = areas[i];
            if (!area || !area.isActiveAndEnabled)
            {
                continue;
            }

            if (!IsGreydwarfNest(area))
            {
                continue;
            }

            if (Vector3.Distance(area.transform.position, from) > SearchRadius)
            {
                continue;
            }

            list.Add(area);
        }

        list.Sort(
            (a, b) =>
                Vector3
                    .Distance(a.transform.position, from)
                    .CompareTo(Vector3.Distance(b.transform.position, from))
        );
        return list;
    }

    internal static bool IsGreydwarfNest(SpawnArea area)
    {
        if (!area)
        {
            return false;
        }

        var nview = area.GetComponentInParent<ZNetView>();
        string name = CleanName(nview ? nview.gameObject.name : area.gameObject.name);

        // Exact prefab name (verified on the real asset): Spawner_GreydwarfNest.
        // CleanName removes the Unity "(Clone)" suffix of the runtime object.
        return name.Equals("Spawner_GreydwarfNest", StringComparison.OrdinalIgnoreCase);
    }

    internal static string DisplayName(SpawnArea area)
    {
        if (!area)
        {
            return "none";
        }

        var nview = area.GetComponentInParent<ZNetView>();
        string name = CleanName(nview ? nview.gameObject.name : area.gameObject.name);
        return string.IsNullOrEmpty(name) ? "nest" : name;
    }

    internal static string DescribePrefabs(SpawnArea area)
    {
        if (!area || area.m_prefabs == null || area.m_prefabs.Count == 0)
        {
            return "unknown";
        }

        float total = 0f;
        foreach (SpawnArea.SpawnData data in area.m_prefabs)
        {
            if (data != null && data.m_prefab)
            {
                total += Mathf.Max(0f, data.m_weight);
            }
        }

        var parts = new List<string>();
        foreach (SpawnArea.SpawnData data in area.m_prefabs)
        {
            if (data == null || !data.m_prefab)
            {
                continue;
            }

            string percent =
                total > 0f
                    ? Mathf.RoundToInt(100f * Mathf.Max(0f, data.m_weight) / total) + "%"
                    : "?";
            parts.Add(CleanName(data.m_prefab.name) + " " + percent);
        }

        return string.Join(" · ", parts);
    }

    internal static string CleanName(string name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return "";
        }

        return name.Replace("(Clone)", "").Trim();
    }
}
