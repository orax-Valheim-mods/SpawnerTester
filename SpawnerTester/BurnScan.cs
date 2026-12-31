namespace SpawnerTester;

internal enum CellKind
{
    NoFloor = 0,
    Blocked = 1,
    FireDamage = 2,
    BurningMarker = 3,
    Safe = 4,
}

internal sealed class ScanCell
{
    internal int Ix;
    internal int Iz;
    internal Vector3 Point;
    internal CellKind Kind;
}

internal sealed class SafeCluster
{
    internal Vector3 Center;
    internal float Area;
    internal float DistanceToNest;
}

// Spawnable and no-damage scan cells in the test sector.
internal struct ScanStats
{
    internal int SpawnCount;
    internal float SpawnNearest;
    internal float SpawnFarthest;
    internal int SafeCount;
    internal float SafeNearest;
    internal float SafeFarthest;
    internal int RangeSafeCount;
    internal float RangeSafeNearest;
    internal float RangeSafeFarthest;
}

internal sealed class ScanResult
{
    internal SpawnArea Nest;
    internal Vector3 Origin;
    internal float Radius;
    internal float CellSize;
    internal string NestName = "";
    internal string NestPrefabs = "";

    internal readonly List<ScanCell> Cells = new();
    internal readonly List<SafeCluster> Clusters = new();
    internal readonly List<Vector3> SafeSamples = new();

    // Safe points at a limit: a structure or the spawn edge is next to them.
    internal readonly List<ScanCell> LimitPoints = new();
    private HashSet<Vector2Int> _noDamageContour;

    internal float AreaSpawnable;
    internal float AreaSafe;
    internal float AreaMarker;

    internal int CountSpawnable;
    internal int CountSafe;

    // Distance from the nest centre to the nearest and farthest spawnable
    // point on the scan grid. -1 when the grid has no spawn point.
    internal float NearestPointDistance = -1f;
    internal float FarthestPointDistance = -1f;

    // The same distances for the no-damage cells only.
    internal float NearestSafeDistance = -1f;
    internal float FarthestSafeDistance = -1f;
    internal int CountFire;
    internal int CountMarker;
    internal int CountBlocked;
    internal int CountNoFloor;

    // Random points tested with the exact FindSpawnPoint rule.
    internal int RandomValid;
    internal int RandomFire;
    internal int RandomMarker;
    internal int RandomSafe;

    // Valid vanilla samples that stand on a building piece, such as a roof.
    internal int NestSamplesOnPiece;
    internal readonly Dictionary<string, int> NestSamplePieces = new();

    internal bool HasSafe => Clusters.Count > 0;
    internal bool HasSpawnable => CountSpawnable > 0;

    internal float RandomSafePercent => RandomValid > 0 ? 100f * RandomSafe / RandomValid : 0f;

    internal SafeCluster NearestCluster
    {
        get
        {
            SafeCluster best = null;
            foreach (SafeCluster cluster in Clusters)
            {
                if (best == null || cluster.DistanceToNest < best.DistanceToNest)
                {
                    best = cluster;
                }
            }

            return best;
        }
    }

    // Cells on the edge of a no-damage area: a no-damage cell (green Safe or
    // yellow BurningMarker) with at least one of its four neighbours not
    // no-damage, or outside the scanned grid. Four neighbours match the safe
    // area clusters made by BuildClusters.
    internal HashSet<Vector2Int> GetNoDamageContour()
    {
        if (_noDamageContour != null)
        {
            return _noDamageContour;
        }

        var noDamage = new HashSet<Vector2Int>();
        foreach (ScanCell cell in Cells)
        {
            if (cell.Kind == CellKind.Safe || cell.Kind == CellKind.BurningMarker)
            {
                noDamage.Add(new Vector2Int(cell.Ix, cell.Iz));
            }
        }

        var contour = new HashSet<Vector2Int>();
        if (noDamage.Count > 0)
        {
            int[] dx = { 1, -1, 0, 0 };
            int[] dz = { 0, 0, 1, -1 };
            foreach (ScanCell cell in Cells)
            {
                if (cell.Kind != CellKind.Safe && cell.Kind != CellKind.BurningMarker)
                {
                    continue;
                }

                for (int i = 0; i < 4; i++)
                {
                    if (!noDamage.Contains(new Vector2Int(cell.Ix + dx[i], cell.Iz + dz[i])))
                    {
                        contour.Add(new Vector2Int(cell.Ix, cell.Iz));
                        break;
                    }
                }
            }
        }

        _noDamageContour = contour;
        return contour;
    }

    // Number of no-damage contour points inside the plan's distance and angle
    // range. The test grid rechecks the spawn rule, so this count does the same
    // and the estimate matches the queued points.
    internal int CountNoDamageContour(TestPlan plan)
    {
        if (plan == null || !Nest || Cells.Count == 0 || CellSize <= 0f)
        {
            return 0;
        }

        int count = 0;
        foreach (Vector2Int key in GetNoDamageContour())
        {
            float x = (key.x + 0.5f) * CellSize;
            float z = (key.y + 0.5f) * CellSize;
            float distance = Mathf.Sqrt(x * x + z * z);
            if (distance < plan.Min || distance > plan.Outer)
            {
                continue;
            }

            if (!plan.HasAngle(x, z))
            {
                continue;
            }

            Vector3 probe = Nest.transform.position + new Vector3(x, 0f, z);
            if (!NestUtil.TryFindSpawnPoint(Nest, probe, out _))
            {
                continue;
            }

            count++;
        }

        return count;
    }

    // Counts and distances of the spawnable and no-damage cells in the angle
    // range of the plan, plus the no-damage cells inside the test distance
    // range. One pass covers all readouts. With no angle and a full distance
    // range, the whole-scan values are already the answer.
    internal ScanStats GetStats(TestPlan plan)
    {
        var stats = new ScanStats
        {
            SpawnNearest = -1f,
            SpawnFarthest = -1f,
            SafeNearest = -1f,
            SafeFarthest = -1f,
            RangeSafeNearest = -1f,
            RangeSafeFarthest = -1f,
        };

        if (plan == null || !Nest || Cells.Count == 0)
        {
            return stats;
        }

        float outer = plan.Outer;
        bool rangeLimited = plan.Min > 0f || outer < Radius;
        if (!plan.AngleActive && !rangeLimited)
        {
            stats.SpawnCount = CountSpawnable;
            stats.SpawnNearest = NearestPointDistance;
            stats.SpawnFarthest = FarthestPointDistance;
            stats.SafeCount = CountSafe;
            stats.SafeNearest = NearestSafeDistance;
            stats.SafeFarthest = FarthestSafeDistance;
            stats.RangeSafeCount = CountSafe;
            stats.RangeSafeNearest = NearestSafeDistance;
            stats.RangeSafeFarthest = FarthestSafeDistance;
            return stats;
        }

        Vector3 center = Nest.transform.position;
        foreach (ScanCell cell in Cells)
        {
            if (
                cell.Kind != CellKind.FireDamage
                && cell.Kind != CellKind.BurningMarker
                && cell.Kind != CellKind.Safe
            )
            {
                continue;
            }

            float dx = cell.Point.x - center.x;
            float dz = cell.Point.z - center.z;
            if (!plan.HasAngle(dx, dz))
            {
                continue;
            }

            float distance = Mathf.Sqrt(dx * dx + dz * dz);
            if (plan.AngleActive)
            {
                stats.SpawnCount++;
                if (stats.SpawnNearest < 0f || distance < stats.SpawnNearest)
                {
                    stats.SpawnNearest = distance;
                }

                if (distance > stats.SpawnFarthest)
                {
                    stats.SpawnFarthest = distance;
                }
            }

            if (cell.Kind != CellKind.Safe)
            {
                continue;
            }

            if (plan.AngleActive)
            {
                stats.SafeCount++;
                if (stats.SafeNearest < 0f || distance < stats.SafeNearest)
                {
                    stats.SafeNearest = distance;
                }

                if (distance > stats.SafeFarthest)
                {
                    stats.SafeFarthest = distance;
                }
            }

            if (distance < plan.Min || distance > outer)
            {
                continue;
            }

            stats.RangeSafeCount++;
            if (stats.RangeSafeNearest < 0f || distance < stats.RangeSafeNearest)
            {
                stats.RangeSafeNearest = distance;
            }

            if (distance > stats.RangeSafeFarthest)
            {
                stats.RangeSafeFarthest = distance;
            }
        }

        if (!plan.AngleActive)
        {
            stats.SpawnCount = CountSpawnable;
            stats.SpawnNearest = NearestPointDistance;
            stats.SpawnFarthest = FarthestPointDistance;
            stats.SafeCount = CountSafe;
            stats.SafeNearest = NearestSafeDistance;
            stats.SafeFarthest = FarthestSafeDistance;
        }

        return stats;
    }
}

// Uses the spawn rule of SpawnArea.FindSpawnPoint, then tests the fire.
internal static class BurnScan
{
    // The scan report uses this many vanilla points. It is an estimate, not a
    // setting: the witness test itself walks every grid point.
    private const int SampleCount = 600;

    // Light result for the witness test. The test builds its own grid, so the
    // scan is not needed. The limit cells stay empty without a scan.
    internal static ScanResult Light(SpawnArea nest)
    {
        if (!nest)
        {
            return null;
        }

        return new ScanResult
        {
            Nest = nest,
            Origin = nest.transform.position,
            Radius = Mathf.Max(0.5f, nest.m_spawnRadius),
            CellSize = Mod.GridStep,
            NestName = NestUtil.DisplayName(nest),
            NestPrefabs = NestUtil.DescribePrefabs(nest),
        };
    }

    internal static ScanResult Run(SpawnArea nest)
    {
        if (!nest || !ZoneSystem.instance)
        {
            return null;
        }

        float cell = Mod.GridStep;
        float radius = Mathf.Max(0.5f, nest.m_spawnRadius);
        Vector3 origin = nest.transform.position;
        var result = new ScanResult
        {
            Nest = nest,
            Origin = origin,
            Radius = radius,
            CellSize = cell,
            NestName = NestUtil.DisplayName(nest),
            NestPrefabs = NestUtil.DescribePrefabs(nest),
        };

        int half = Mathf.CeilToInt(radius / cell);
        float cellArea = cell * cell;

        // Cells are stored by grid index so neighbours can be found for clusters.
        var map = new Dictionary<long, ScanCell>();
        for (int ix = -half; ix <= half; ix++)
        {
            for (int iz = -half; iz <= half; iz++)
            {
                float x = (ix + 0.5f) * cell;
                float z = (iz + 0.5f) * cell;
                if (x * x + z * z > radius * radius)
                {
                    continue;
                }

                // Same start point as the game: nest Y, XZ inside the radius.
                Vector3 probe = origin + new Vector3(x, 0f, z);
                var entry = new ScanCell { Ix = ix, Iz = iz };

                float height;
                if (!ZoneSystem.instance.FindFloor(probe, out height))
                {
                    entry.Kind = CellKind.NoFloor;
                    entry.Point = probe;
                    result.CountNoFloor++;
                }
                else if (!NestUtil.TryFindSpawnPoint(nest, probe, out Vector3 spawnPoint))
                {
                    entry.Kind = CellKind.Blocked;
                    entry.Point = new Vector3(probe.x, height + 0.1f, probe.z);
                    result.CountBlocked++;
                }
                else
                {
                    entry.Point = spawnPoint;

                    if (BurnTest.IsInFireDamage(entry.Point))
                    {
                        entry.Kind = CellKind.FireDamage;
                        result.CountFire++;
                        result.CountSpawnable++;
                        result.AreaSpawnable += cellArea;
                    }
                    else if (BurnTest.IsInBurningArea(entry.Point))
                    {
                        entry.Kind = CellKind.BurningMarker;
                        result.CountMarker++;
                        result.AreaMarker += cellArea;
                        result.CountSpawnable++;
                        result.AreaSpawnable += cellArea;
                    }
                    else
                    {
                        entry.Kind = CellKind.Safe;
                        result.CountSafe++;
                        result.AreaSafe += cellArea;
                        result.CountSpawnable++;
                        result.AreaSpawnable += cellArea;
                    }

                    float pointDistance = Mathf.Sqrt(x * x + z * z);
                    if (
                        result.NearestPointDistance < 0f
                        || pointDistance < result.NearestPointDistance
                    )
                    {
                        result.NearestPointDistance = pointDistance;
                    }

                    if (pointDistance > result.FarthestPointDistance)
                    {
                        result.FarthestPointDistance = pointDistance;
                    }

                    if (entry.Kind == CellKind.Safe)
                    {
                        if (
                            result.NearestSafeDistance < 0f
                            || pointDistance < result.NearestSafeDistance
                        )
                        {
                            result.NearestSafeDistance = pointDistance;
                        }

                        if (pointDistance > result.FarthestSafeDistance)
                        {
                            result.FarthestSafeDistance = pointDistance;
                        }
                    }
                }

                result.Cells.Add(entry);
                map[Key(ix, iz)] = entry;
            }
        }

        BuildClusters(result, map, cellArea);
        CollectLimitPoints(result, map);
        SampleRandomPoints(result, nest);
        return result;
    }

    // A point is at a limit when the nest can spawn there, but a neighbour
    // cell cannot: the ground or a structure blocks it, or the neighbour is
    // outside the spawn radius. A witness there is as close as possible to
    // the limit, so it has the best chance to stay out of the fire.
    private static void CollectLimitPoints(ScanResult result, Dictionary<long, ScanCell> map)
    {
        int[] dx = { -1, 0, 1, -1, 1, -1, 0, 1 };
        int[] dz = { -1, -1, -1, 0, 0, 1, 1, 1 };

        foreach (ScanCell cell in result.Cells)
        {
            if (!IsWalkable(cell.Kind))
            {
                continue;
            }

            for (int d = 0; d < 8; d++)
            {
                ScanCell neighbour;
                if (!map.TryGetValue(Key(cell.Ix + dx[d], cell.Iz + dz[d]), out neighbour))
                {
                    result.LimitPoints.Add(cell);
                    break;
                }

                if (neighbour.Kind == CellKind.Blocked || neighbour.Kind == CellKind.NoFloor)
                {
                    result.LimitPoints.Add(cell);
                    break;
                }
            }
        }
    }

    // The real nest method picks the sample points. No copy is used here: a
    // sample that is not a real nest point would be misleading.
    private static void SampleRandomPoints(ScanResult result, SpawnArea nest)
    {
        if (!NestUtil.RealSpawnSupported)
        {
            return;
        }

        int samples = SampleCount;
        for (int i = 0; i < samples; i++)
        {
            Vector3 point;
            if (!NestUtil.TryFindSpawnPoint(nest, out point))
            {
                continue;
            }

            result.RandomValid++;

            Piece piece = BurnScan.PieceUnder(point);
            if (piece)
            {
                string name = piece.gameObject.name.Replace("(Clone)", "");
                result.NestSamplesOnPiece++;
                result.NestSamplePieces.TryGetValue(name, out int count);
                result.NestSamplePieces[name] = count + 1;
                if (count == 0)
                {
                    Mod.Log.LogInfo(
                        "Vanilla sample on a piece: "
                            + name
                            + " at "
                            + point
                            + " (ground only: "
                            + nest.m_onGroundOnly
                            + ")."
                    );
                }
            }

            if (BurnTest.IsInFireDamage(point))
            {
                result.RandomFire++;
            }
            else
            {
                result.RandomSafe++;
                if (result.SafeSamples.Count < 40)
                {
                    result.SafeSamples.Add(point);
                }

                if (BurnTest.IsInBurningArea(point))
                {
                    result.RandomMarker++;
                }
            }
        }
    }

    private static int s_floorMask = int.MinValue;

    // Finds the building piece under a real spawn point. The FindFloor call
    // already proved that a floor exists; this only names it for the check.
    // The short ray starts just above the point, so a roof above a ground
    // point is not mistaken for the floor.
    internal static Piece PieceUnder(Vector3 point)
    {
        if (s_floorMask == int.MinValue)
        {
            s_floorMask = LayerMask.GetMask("piece", "static_solid");
        }

        if (
            !Physics.Raycast(
                point + Vector3.up * 0.05f,
                Vector3.down,
                out RaycastHit hit,
                0.5f,
                s_floorMask,
                QueryTriggerInteraction.Ignore
            )
        )
        {
            return null;
        }

        return hit.collider ? hit.collider.GetComponentInParent<Piece>() : null;
    }

    private static void BuildClusters(
        ScanResult result,
        Dictionary<long, ScanCell> map,
        float cellArea
    )
    {
        var visited = new HashSet<long>();
        foreach (ScanCell cell in result.Cells)
        {
            long startKey = Key(cell.Ix, cell.Iz);
            if (!IsWalkable(cell.Kind) || visited.Contains(startKey))
            {
                continue;
            }

            var members = new List<ScanCell>();
            var queue = new Queue<ScanCell>();
            queue.Enqueue(cell);
            visited.Add(startKey);

            while (queue.Count > 0)
            {
                ScanCell current = queue.Dequeue();
                members.Add(current);

                int[] dx = { 1, -1, 0, 0 };
                int[] dz = { 0, 0, 1, -1 };
                for (int d = 0; d < 4; d++)
                {
                    long nkey = Key(current.Ix + dx[d], current.Iz + dz[d]);
                    if (visited.Contains(nkey))
                    {
                        continue;
                    }

                    ScanCell neighbour;
                    if (map.TryGetValue(nkey, out neighbour) && IsWalkable(neighbour.Kind))
                    {
                        visited.Add(nkey);
                        queue.Enqueue(neighbour);
                    }
                }
            }

            Vector3 sum = Vector3.zero;
            foreach (ScanCell member in members)
            {
                sum += member.Point;
            }

            var cluster = new SafeCluster
            {
                Center = sum / members.Count,
                Area = members.Count * cellArea,
            };
            cluster.DistanceToNest = Vector3.Distance(
                new Vector3(cluster.Center.x, result.Origin.y, cluster.Center.z),
                result.Origin
            );
            result.Clusters.Add(cluster);
        }

        result.Clusters.Sort((a, b) => b.Area.CompareTo(a.Area));
    }

    private static bool IsWalkable(CellKind kind)
    {
        return kind == CellKind.Safe || kind == CellKind.BurningMarker;
    }

    internal static long Key(int ix, int iz)
    {
        return ((long)ix << 32) | (uint)iz;
    }
}

// One-shot check on world load: can the vanilla FindSpawnPoint put a point on
// a building piece? It logs the live m_onGroundOnly value and the piece names.
internal sealed class VanillaCheck : MonoBehaviour
{
    private const int SampleCount = 600;
    private const string RoofPiece = "wood_roof_ocorner_45";

    private bool _done;
    private float _next;

    private void Start()
    {
        TryCheck();
    }

    private void Update()
    {
        TryCheck();
    }

    private void TryCheck()
    {
        if (_done || Time.time < _next)
        {
            return;
        }

        _next = Time.time + 1f;
        Player player = Player.m_localPlayer;
        if (!player || !ZNetScene.instance || !NestUtil.RealSpawnSupported)
        {
            return;
        }

        SpawnArea nest = NestUtil.FindNearest(player.transform.position);
        if (!nest)
        {
            return;
        }

        _done = true;
        int samples = SampleCount;
        int valid = 0;
        int onPiece = 0;
        int roof = 0;
        Vector3 roofPoint = Vector3.zero;
        var pieces = new Dictionary<string, int>();
        for (int i = 0; i < samples; i++)
        {
            Vector3 point;
            if (!NestUtil.TryFindSpawnPoint(nest, out point))
            {
                continue;
            }

            valid++;
            Piece piece = BurnScan.PieceUnder(point);
            if (!piece)
            {
                continue;
            }

            onPiece++;
            string name = piece.gameObject.name.Replace("(Clone)", "");
            int count;
            pieces.TryGetValue(name, out count);
            pieces[name] = count + 1;
            if (name == RoofPiece)
            {
                roof++;
                if (roof == 1)
                {
                    roofPoint = point;
                }
            }
        }

        var names = new List<string>();
        foreach (KeyValuePair<string, int> pair in pieces)
        {
            names.Add(pair.Key + ": " + pair.Value);
        }

        Mod.Log.LogInfo(
            "[Vanilla check] nest "
                + NestUtil.DisplayName(nest)
                + " at "
                + nest.transform.position.ToString("F1")
                + "; ground only: "
                + nest.m_onGroundOnly
                + "; valid: "
                + valid
                + "/"
                + samples
                + "; on a piece: "
                + onPiece
                + "; pieces: "
                + string.Join(", ", names)
                + "; "
                + RoofPiece
                + ": "
                + roof
        );
        if (roof > 0)
        {
            Mod.Log.LogInfo("[Vanilla check] first " + RoofPiece + " point: " + roofPoint);
        }
        else
        {
            Mod.Log.LogInfo(
                "[Vanilla check] no " + RoofPiece + " point in " + samples + " samples."
            );
        }
    }
}
