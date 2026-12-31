namespace SpawnerTester;

// An invulnerable level 1 Greydwarf used as a fire probe. Its AI is off, but
// its body stays a normal physics body: it falls, stands and collides. The
// damage patch records every hit with fire damage that the game tries to
// apply to it.
internal sealed class BurnProbe : MonoBehaviour
{
    internal Character Character;
    internal bool Pinned;
    internal int FireHits { get; private set; }

    private Rigidbody _body;
    private Collider[] _colliders;

    internal static BurnProbe Spawn(GameObject prefab, Vector3 point)
    {
        if (!prefab)
        {
            return null;
        }

        GameObject go = UnityEngine.Object.Instantiate(
            prefab,
            point,
            Quaternion.Euler(0f, UnityEngine.Random.Range(0, 360), 0f)
        );
        BurnProbe probe = Setup(go, point);
        if (!probe)
        {
            UnityEngine.Object.Destroy(go);
        }

        return probe;
    }

    // Turns a real Greydwarf from the nest spawner into a witness. The nest
    // already created the body; this only adds the test behavior.
    internal static BurnProbe Attach(Character character, Vector3 point)
    {
        if (!character)
        {
            return null;
        }

        return Setup(character.gameObject, point);
    }

    private static BurnProbe Setup(GameObject go, Vector3 point)
    {
        if (!go)
        {
            return null;
        }

        go.name = "BurnProbe";

        // The Greydwarf prefab is persistent. A probe must never be saved: a
        // save during the test would write a 1e6 HP Greydwarf into the world.
        // A real nest spawn is made non-persistent too: it is a test body and
        // the test removes it after its point.
        var nview = go.GetComponent<ZNetView>();
        if (nview && nview.GetZDO() != null)
        {
            nview.GetZDO().Persistent = false;
        }

        // The probe is local. ZSyncTransform would sync it to other clients and
        // write body velocity on ownership. The probe does not need that.
        var sync = go.GetComponent<ZSyncTransform>();
        if (sync)
        {
            sync.enabled = false;
        }

        Character character = go.GetComponent<Character>();
        if (!character || character.IsDead())
        {
            return null;
        }

        character.m_name = "Greydwarf witness";

        // The test uses the same body as a normal nest spawn: level 1. The
        // high health below only keeps the witness alive; it does not change
        // the body.
        character.SetLevel(1);

        // A witness must keep its point. Other Greydwarfs cannot push it.
        if (Mod.NoGreydwarfPush.Value)
        {
            GreydwarfPushGuard.Add(character);
        }

        var ai = go.GetComponent<BaseAI>();
        if (ai)
        {
            ai.enabled = false;
        }

        var monster = go.GetComponent<MonsterAI>();
        if (monster)
        {
            monster.enabled = false;
        }

        var drops = go.GetComponent<CharacterDrop>();
        if (drops)
        {
            drops.SetDropsEnabled(false);
        }

        if (character.IsOwner())
        {
            character.SetMaxHealth(1000000f);
            character.SetHealth(1000000f);
        }

        var probe = go.AddComponent<BurnProbe>();
        probe.Character = character;
        probe._body = go.GetComponent<Rigidbody>();
        probe._colliders = go.GetComponentsInChildren<Collider>();
        probe.Place(point);
        return probe;
    }

    internal void Place(Vector3 point)
    {
        FireHits = 0;
        transform.position = point;

        if (_body)
        {
            // Let the body fall and stand on the ground like a real creature.
            // Clear the old velocity so the move does not throw it away.
            _body.isKinematic = false;
            _body.useGravity = true;
            _body.constraints = RigidbodyConstraints.None;
            _body.linearVelocity = Vector3.zero;
            _body.angularVelocity = Vector3.zero;
        }

        Physics.SyncTransforms();

        // The option can be turned on after a witness was created.
        if (Character && Mod.NoGreydwarfPush.Value)
        {
            GreydwarfPushGuard.Add(Character);
        }

        // Remove the fire status of the previous point before the new test.
        ClearBurning();
    }

    // The safe spot is final. Freeze the body so it cannot slide on a slope or
    // be pushed after the test: the marker must stay on the point that passed.
    // Keep the body dynamic: the game still writes its velocity every frame,
    // and a kinematic body would flood the log with Unity warnings. A frozen
    // body still takes fire damage. Place() frees it again.
    internal void Pin()
    {
        Pinned = true;
        if (!_body)
        {
            return;
        }

        _body.linearVelocity = Vector3.zero;
        _body.angularVelocity = Vector3.zero;
        _body.constraints = RigidbodyConstraints.FreezeAll;
    }

    // Witnesses must not push each other. Only the witness-to-witness pairs
    // are ignored: the ground, the walls and the pieces still collide.
    internal void IgnoreCollisions(BurnProbe other)
    {
        if (!other || _colliders == null || other._colliders == null)
        {
            return;
        }

        for (int i = 0; i < _colliders.Length; i++)
        {
            Collider mine = _colliders[i];
            if (!mine)
            {
                continue;
            }

            for (int j = 0; j < other._colliders.Length; j++)
            {
                Collider theirs = other._colliders[j];
                if (theirs)
                {
                    Physics.IgnoreCollision(mine, theirs, true);
                }
            }
        }
    }

    internal void NotifyHit(HitData hit)
    {
        bool fire = hit.m_damage.m_fire > 0f;
        bool burningHit =
            hit.GetTotalDamage() > 0f && hit.m_statusEffectHash == SEMan.s_statusEffectBurning;

        if (fire || burningHit)
        {
            FireHits++;
        }
    }

    internal void ClearBurning()
    {
        if (!Character)
        {
            return;
        }

        SEMan seman = Character.GetSEMan();
        if (seman != null)
        {
            seman.RemoveStatusEffect(SEMan.s_statusEffectBurning, quiet: true);
        }
    }

    internal bool HasBurning()
    {
        if (!Character)
        {
            return false;
        }

        SEMan seman = Character.GetSEMan();
        return seman != null && seman.HaveStatusEffect(SEMan.s_statusEffectBurning);
    }

    internal bool IsAlive => Character && !Character.IsDead();

    internal void Remove()
    {
        var nview = GetComponent<ZNetView>();
        if (nview && nview.IsValid() && ZNetScene.instance)
        {
            nview.Destroy();
        }
        else
        {
            UnityEngine.Object.Destroy(gameObject);
        }
    }
}
