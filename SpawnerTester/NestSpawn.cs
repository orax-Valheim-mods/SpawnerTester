using System;
using System.Reflection;

namespace SpawnerTester;

// How the panel creates a Greydwarf.
internal enum GreydwarfSpawnMethod
{
    Instantiate,
    NestSpawner,
}

// Creates one real Greydwarf with the nest's own spawn code. The next
// FindSpawnPoint call returns the requested point, the nest timer is put past
// the chosen interval, and the creature limits are raised for that one spawn.
// The nest's update tick is moved to the chosen interval too, because the game
// checks a nest only every 2 s. The old values come back as soon as the nest
// runs SpawnOne, or on timeout.
internal static class NestSpawn
{
    // SpawnArea.Awake calls InvokeRepeating("UpdateSpawn", 2f, 2f). The
    // request re-installs that repeating call at the chosen interval, so a
    // value under 2 s is real instead of waiting for the game's next check.
    private const float VanillaTick = 2f;
    private const string TickMethod = "UpdateSpawn";

    private static bool s_tickChecked;
    private static bool s_tickSupported = true;
    private static bool s_tickChanged;

    internal static bool Pending => s_nest != null;

    // A test witness spawn changes the nest for one spawn. The test does this
    // for every point, so it must not write a spawn message for each one. The
    // frame check also covers a log postfix that runs after Finish.
    internal static bool Quiet => s_quiet || Time.frameCount == s_quietFrame;

    internal static string Status { get; private set; } = "No nest spawn yet.";

    private static SpawnArea s_nest;
    private static Vector3 s_point;
    private static string s_where = "";
    private static float s_startedAt;
    private static float s_requested;
    private static float s_deadline;
    private static bool s_inSpawnOne;
    private static bool s_forced;
    private static float s_oldInterval;
    private static int s_oldMaxNear;
    private static int s_oldMaxTotal;
    private static float s_oldLevelupChance;
    private static List<SpawnArea.SpawnData> s_oldPrefabs;
    private static bool s_saved;
    private static bool s_quiet;
    private static int s_quietFrame = -1;
    private static Action<Character> s_onFinished;

    // Asks the nest for one spawn at the point. The nest itself runs SpawnOne
    // on its next update. The request moves that update to the chosen
    // interval, and the timer is already past it.
    internal static bool Request(
        SpawnArea nest,
        Vector3 point,
        float interval,
        Action<Character> onFinished = null,
        bool quiet = false
    )
    {
        if (Pending)
        {
            Status = "A nest spawn is already waiting.";
            return false;
        }

        // The delay starts with the request itself, not with the tick setup.
        s_startedAt = Time.time;
        s_tickChanged = false;

        if (!nest)
        {
            Status = "No Greydwarf nest found.";
            return false;
        }

        if (SpawnSystem.m_nospawn)
        {
            Status = "Spawning is disabled by the nospawn command.";
            return false;
        }

        Vector3 center = nest.transform.position;
        float dx = point.x - center.x;
        float dz = point.z - center.z;
        float radius = Mathf.Max(0.5f, nest.m_spawnRadius);
        if (dx * dx + dz * dz > radius * radius + 0.0001f)
        {
            Status = "The point is outside the nest spawn radius (" + Mod.Meters(radius) + ").";
            return false;
        }

        // The point goes through the nest's own vector rule first: a floor
        // must exist under it, and the point must not be blocked above when
        // the nest requires ground. If the rule rejects the point, the exact
        // point is used, so the panel still makes a Greydwarf there.
        Vector3 spawnPoint;
        if (
            !NestUtil.TryFindSpawnPoint(
                nest,
                new Vector3(point.x, center.y, point.z),
                out spawnPoint
            )
        )
        {
            spawnPoint = point;
            Mod.Log?.LogWarning("[spawn] the nest rule rejects this point: using the exact point.");
        }

        s_nest = nest;
        s_quiet = quiet;
        s_point = spawnPoint;
        s_where =
            spawnPoint.x.ToString("0.##")
            + " / "
            + spawnPoint.y.ToString("0.##")
            + " / "
            + spawnPoint.z.ToString("0.##");

        // Keep the live values, so this one spawn changes nothing after it.
        // The timer is not kept: a normal spawn leaves it at 0.
        s_oldInterval = nest.m_spawnIntervalSec;
        s_oldMaxNear = nest.m_maxNear;
        s_oldMaxTotal = nest.m_maxTotal;
        s_oldLevelupChance = nest.m_levelupChance;
        s_saved = true;

        // The nest can pick a Greydwarf, a Brute or a Shaman. The panel and
        // the AI check promise a normal Greydwarf: keep only that prefab for
        // this one spawn, then put the nest's own list back.
        s_oldPrefabs = null;
        GameObject normal = ZNetScene.instance ? ZNetScene.instance.GetPrefab("Greydwarf") : null;
        if (normal && nest.m_prefabs != null && nest.m_prefabs.Count > 0)
        {
            s_oldPrefabs = new List<SpawnArea.SpawnData>(nest.m_prefabs);
            nest.m_prefabs.Clear();
            nest.m_prefabs.Add(
                new SpawnArea.SpawnData
                {
                    m_prefab = normal,
                    m_weight = 1f,
                    m_minLevel = 1,
                    m_maxLevel = 1,
                }
            );
        }

        float wait = Mathf.Clamp(interval, 0.1f, 30f);
        nest.m_spawnIntervalSec = wait;
        nest.m_spawnTimer = wait + 0.1f;

        // The timer is already past the interval, so the first check spawns.
        // Move that first check to the chosen interval: the game's own tick is
        // 2 s, which would make every shorter interval wait for that tick.
        if (EnsureTick())
        {
            SetTick(nest, wait);
            s_tickChanged = true;
        }

        // The nest refuses a spawn above these counts. Raise them for this one
        // spawn; Finish puts the old limits back.
        nest.m_maxNear = Mathf.Max(nest.m_maxNear, 10000);
        nest.m_maxTotal = Mathf.Max(nest.m_maxTotal, 10000);

        // The panel promises a normal level 1 Greydwarf; keep the nest's
        // level-up roll off for this one spawn.
        nest.m_levelupChance = 0f;

        s_inSpawnOne = false;
        s_forced = false;
        s_requested = wait;
        s_deadline = s_startedAt + wait + 3f;
        s_onFinished = onFinished;
        Status = "Waiting for the nest to spawn at " + s_where + "...";
        if (!quiet)
        {
            Mod.Log?.LogInfo(
                "[spawn] nest spawner: point "
                    + s_where
                    + ", wait "
                    + wait.ToString("0.##")
                    + " s (nest tick)."
            );
        }

        return true;
    }

    // The game's tick method is looked up once. If a game update renames it,
    // the request still works, but the nest waits for its normal 2 s check.
    private static bool EnsureTick()
    {
        if (s_tickChecked)
        {
            return s_tickSupported;
        }

        s_tickChecked = true;
        s_tickSupported =
            typeof(SpawnArea).GetMethod(
                TickMethod,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic
            ) != null;
        if (!s_tickSupported)
        {
            Mod.Log?.LogWarning(
                "SpawnArea.UpdateSpawn not found: the nest interval uses the game's 2 s tick."
            );
        }

        return s_tickSupported;
    }

    private static void SetTick(SpawnArea nest, float tick)
    {
        nest.CancelInvoke(TickMethod);
        nest.InvokeRepeating(TickMethod, tick, tick);
    }

    // Restores the nest if the spawn never comes.
    internal static void Tick()
    {
        if (!Pending || Time.time < s_deadline)
        {
            return;
        }

        Finish(null, "The nest did not spawn after " + DelayText() + ".");
    }

    internal static void Cancel(bool announce)
    {
        if (Pending)
        {
            Finish(null, "Nest spawn cancelled after " + DelayText() + ".", announce);
        }
    }

    // The real wait from the request to the spawn, with the value that was
    // asked for, so the log can show whether the interval was respected.
    private static string DelayText()
    {
        return DelayText(Time.time - s_startedAt);
    }

    private static string DelayText(float elapsed)
    {
        return elapsed.ToString("0.00") + " s (requested " + s_requested.ToString("0.##") + " s)";
    }

    // Called by the FindSpawnPoint prefix. The point is given once, and only
    // while SpawnOne runs, so a scan or a test call is never changed.
    internal static bool TryForcePoint(SpawnArea area, out Vector3 point)
    {
        point = s_point;
        if (!Pending || !s_inSpawnOne || s_forced || area != s_nest)
        {
            return false;
        }

        s_forced = true;
        // The log postfix reads these two values, even when it runs on a
        // skipped original.
        NestUtil.LastSpawnPoint = s_point;
        NestUtil.LastSpawnBurning = BurnTest.IsInFireDamage(s_point);
        return true;
    }

    // Snapshots the characters before SpawnOne, so the new one can be found.
    internal static void BeginSpawnOne(SpawnArea area, out List<Character> before)
    {
        before = null;
        if (!Pending || area != s_nest || s_inSpawnOne)
        {
            return;
        }

        s_inSpawnOne = true;
        before = new List<Character>(Character.GetAllCharacters());
    }

    internal static void EndSpawnOne(SpawnArea area, bool result, List<Character> before)
    {
        if (!Pending || area != s_nest || before == null)
        {
            return;
        }

        s_inSpawnOne = false;
        // Capture the end of SpawnOne before the character scan, so the
        // measured wait is the spawn time, not the scan time.
        float elapsed = Time.time - s_startedAt;
        Character found = result ? FindNew(before) : null;

        // A level-up can still slip through; the panel always wants a
        // normal level 1 Greydwarf.
        if (found && found.GetLevel() > 1)
        {
            found.SetLevel(1);
        }

        string message;
        if (found)
        {
            message =
                "The nest spawned a Greydwarf at " + s_where + " after " + DelayText(elapsed) + ".";
        }
        else
        {
            message =
                "The nest did not spawn: "
                + (result ? "no new Greydwarf appeared" : NestUtil.DescribeSpawnFailure(area))
                + " after "
                + DelayText(elapsed)
                + ".";
        }

        Finish(found, message);
    }

    private static Character FindNew(List<Character> before)
    {
        Character best = null;
        float bestScore = float.MaxValue;
        List<Character> now = Character.GetAllCharacters();
        for (int i = 0; i < now.Count; i++)
        {
            Character character = now[i];
            if (!character || before.Contains(character))
            {
                continue;
            }

            float distance = Vector3.Distance(character.transform.position, s_point);
            if (distance > 3f)
            {
                continue;
            }

            bool greydwarf =
                character.gameObject.name.IndexOf("Greydwarf", StringComparison.OrdinalIgnoreCase)
                >= 0;
            float score = distance + (greydwarf ? 0f : 10f);
            if (score < bestScore)
            {
                bestScore = score;
                best = character;
            }
        }

        return best;
    }

    private static void Finish(Character spawned, string message, bool announce = true)
    {
        bool quiet = s_quiet;
        SpawnArea nest = s_nest;
        if (s_saved && nest)
        {
            nest.m_spawnIntervalSec = s_oldInterval;
            // UpdateSpawn leaves the timer at 0 after a spawn. Keeping the old
            // timer could make the nest spawn again at a random point.
            nest.m_spawnTimer = 0f;
            nest.m_maxNear = s_oldMaxNear;
            nest.m_maxTotal = s_oldMaxTotal;
            nest.m_levelupChance = s_oldLevelupChance;
            if (s_oldPrefabs != null)
            {
                nest.m_prefabs.Clear();
                nest.m_prefabs.AddRange(s_oldPrefabs);
            }

            // The request moved the nest's check to its interval. Put the
            // game's own 2 s tick back for the normal nest spawns.
            if (s_tickChanged)
            {
                SetTick(nest, VanillaTick);
                s_tickChanged = false;
            }
        }

        s_nest = null;
        s_point = default;
        s_where = "";
        s_oldPrefabs = null;
        s_startedAt = 0f;
        s_requested = 0f;
        s_inSpawnOne = false;
        s_forced = false;
        s_saved = false;
        s_tickChanged = false;
        if (s_quiet)
        {
            s_quietFrame = Time.frameCount;
        }

        s_quiet = false;
        Status = message;

        if (spawned)
        {
            if (Mod.NoGreydwarfPush.Value)
            {
                GreydwarfPushGuard.Add(spawned);
            }

            if (!quiet)
            {
                Mod.Log?.LogInfo("[spawn] " + message);
                Mod.Message("Greydwarf spawned by the nest.");
            }
        }
        else
        {
            Mod.Log?.LogWarning("[spawn] " + message);
            if (announce && !quiet)
            {
                Mod.Message(message);
            }
        }

        // The test uses the callback to watch the real Greydwarf. It runs
        // after the nest state is back, so a new request can start here.
        Action<Character> onFinished = s_onFinished;
        s_onFinished = null;
        onFinished?.Invoke(spawned);
    }
}

// Keeps a Greydwarf on its point: it ignores the colliders of every other
// Greydwarf. The ground, the pieces and the player still collide.
internal static class GreydwarfPushGuard
{
    private sealed class Entry
    {
        internal Character Character;
        internal Collider[] Colliders;
        internal readonly HashSet<Character> Ignored = new();
    }

    private static readonly List<Entry> s_entries = new();
    private static float s_next;

    internal static void Add(Character character)
    {
        if (!character)
        {
            return;
        }

        for (int i = s_entries.Count - 1; i >= 0; i--)
        {
            Entry old = s_entries[i];
            if (!old.Character)
            {
                s_entries.RemoveAt(i);
                continue;
            }

            if (old.Character == character)
            {
                return;
            }
        }

        var entry = new Entry
        {
            Character = character,
            Colliders = character.GetComponentsInChildren<Collider>(),
        };
        s_entries.Add(entry);
        Apply(entry);
        s_next = 0f;
    }

    // New Greydwarfs can load after the spawn. A short scan keeps the rule
    // true without a per-frame cost.
    internal static void Tick()
    {
        if (s_entries.Count == 0 || Time.time < s_next)
        {
            return;
        }

        s_next = Time.time + 0.5f;
        for (int i = s_entries.Count - 1; i >= 0; i--)
        {
            Entry entry = s_entries[i];
            if (!entry.Character)
            {
                s_entries.RemoveAt(i);
                continue;
            }

            Apply(entry);
        }
    }

    // Turns the ignored pairs back on. The option can be changed at any time.
    internal static void Clear()
    {
        for (int i = 0; i < s_entries.Count; i++)
        {
            Entry entry = s_entries[i];
            if (!entry.Character)
            {
                continue;
            }

            foreach (Character other in entry.Ignored)
            {
                // Witness-to-witness collisions have their own rule. Do not
                // turn them back on here.
                if (
                    !other
                    || (
                        entry.Character.GetComponent<BurnProbe>() != null
                        && other.GetComponent<BurnProbe>() != null
                    )
                )
                {
                    continue;
                }

                Collider[] theirs = other.GetComponentsInChildren<Collider>();
                for (int a = 0; a < entry.Colliders.Length; a++)
                {
                    Collider mine = entry.Colliders[a];
                    if (!mine)
                    {
                        continue;
                    }

                    for (int b = 0; b < theirs.Length; b++)
                    {
                        if (theirs[b])
                        {
                            Physics.IgnoreCollision(mine, theirs[b], false);
                        }
                    }
                }
            }
        }

        s_entries.Clear();
    }

    private static void Apply(Entry entry)
    {
        List<Character> characters = Character.GetAllCharacters();
        for (int i = 0; i < characters.Count; i++)
        {
            Character other = characters[i];
            if (
                !other
                || other == entry.Character
                || entry.Ignored.Contains(other)
                || !IsGreydwarf(other)
            )
            {
                continue;
            }

            entry.Ignored.Add(other);
            Collider[] theirs = other.GetComponentsInChildren<Collider>();
            for (int a = 0; a < entry.Colliders.Length; a++)
            {
                Collider mine = entry.Colliders[a];
                if (!mine)
                {
                    continue;
                }

                for (int b = 0; b < theirs.Length; b++)
                {
                    if (theirs[b])
                    {
                        Physics.IgnoreCollision(mine, theirs[b], true);
                    }
                }
            }
        }
    }

    // A witness body is a Greydwarf too, even when its object is named
    // BurnProbe.
    private static bool IsGreydwarf(Character character)
    {
        if (!character)
        {
            return false;
        }

        string name = character.gameObject.name;
        return name.IndexOf("Greydwarf", StringComparison.OrdinalIgnoreCase) >= 0
            || character.GetComponent<BurnProbe>() != null;
    }
}
