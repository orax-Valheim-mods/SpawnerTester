namespace SpawnerTester;

// Finds where a Greydwarf would take fire damage.
//
// Verified in the real game code and prefabs (assembly_valheim, bundle c4210710):
// - Fire.Dot(): every m_dotInterval seconds, characters in a sphere of
//   m_dotRadius around the flame take m_fireDamage.
// - Aoe: the brazier (piece_brazierceiling01) uses an Aoe on its "FireBurn"
//   child: m_damage.m_fire = 10, m_useTriggers = 1, m_hitInterval = 1,
//   m_ttl = 0 and m_radius = 4. With m_useTriggers the damage volume is the
//   trigger collider on the Aoe GameObject (SphereCollider, 0.6 m), not
//   m_radius. Aoe.OnTriggerEnter/Stay -> OnHit -> Character.Damage.
// - EffectArea type Burning: only a marker used by the AI. Its m_statusEffect
//   is empty on the brazier, so it does not add a status and does no damage.
//   The real Burning status (SE_Burning) comes from Character.AddFireDamage
//   after a fire hit, and ticks at m_damageInterval (1 s).
internal static class BurnTest
{
    // Real Greydwarf capsule (prefab Greydwarf): radius 0.4, height 1.8038,
    // center y 0.9019. The core segment below is the capsule without its caps.
    private const float BodyRadius = 0.4f;
    private const float BodyLow = 0.4f;
    private const float BodyHigh = 1.4038f;

    // Margin added to the slowest real damage period before a probe is judged.
    private const float WaitMargin = 0.75f;
    private const float WaitMin = 0.5f;
    private const float WaitMax = 3f;

    // Middle of the probe wait, used by the panel duration estimate.
    internal const float WaitEstimate = 2f;

    internal static bool IsInFireDamage(Vector3 groundPoint)
    {
        Vector3 feet = groundPoint + Vector3.up * BodyLow;
        Vector3 head = groundPoint + Vector3.up * BodyHigh;

        List<Fire> fires = Fire.s_fires;
        for (int i = 0; i < fires.Count; i++)
        {
            if (FireCovers(fires[i], feet, head))
            {
                return true;
            }
        }

        List<IMonoUpdater> aoes = Aoe.Instances;
        for (int i = 0; i < aoes.Count; i++)
        {
            Aoe aoe = aoes[i] as Aoe;
            if (aoe && aoe.isActiveAndEnabled && AoeCovers(aoe, feet, head))
            {
                return true;
            }
        }

        return false;
    }

    // Timeout for a probe on this point: one full period of every source that
    // can hit the point, read from the live components, plus a margin. The
    // probe still stops as soon as a fire hit is recorded.
    internal static float ProbeWait(Vector3 groundPoint)
    {
        Vector3 feet = groundPoint + Vector3.up * BodyLow;
        Vector3 head = groundPoint + Vector3.up * BodyHigh;
        float period = 0f;
        bool any = false;

        List<Fire> fires = Fire.s_fires;
        for (int i = 0; i < fires.Count; i++)
        {
            if (FireCovers(fires[i], feet, head))
            {
                any = true;
                period = Mathf.Max(period, fires[i].m_dotInterval);
            }
        }

        List<IMonoUpdater> aoes = Aoe.Instances;
        for (int i = 0; i < aoes.Count; i++)
        {
            Aoe aoe = aoes[i] as Aoe;
            if (aoe && aoe.isActiveAndEnabled && AoeCovers(aoe, feet, head))
            {
                any = true;
                period = Mathf.Max(period, aoe.m_hitInterval);
            }
        }

        if (!any)
        {
            return WaitMin;
        }

        return Mathf.Clamp(period + WaitMargin, WaitMin, WaitMax);
    }

    private static bool FireCovers(Fire fire, Vector3 feet, Vector3 head)
    {
        if (!fire || !fire.isActiveAndEnabled || fire.m_dotRadius <= 0f)
        {
            return false;
        }

        Vector3 center = fire.transform.position;
        return DistancePointSegment(center, feet, head) <= fire.m_dotRadius + BodyRadius;
    }

    private static bool AoeCovers(Aoe aoe, Vector3 feet, Vector3 head)
    {
        if (!aoe.m_hitCharacters || !IsFireAoe(aoe))
        {
            return false;
        }

        if (aoe.m_useTriggers)
        {
            // Trigger damage uses the collider on the Aoe GameObject.
            Collider trigger = aoe.GetComponent<Collider>();
            return trigger && ColliderCovers(trigger, feet, head);
        }

        if (aoe.m_useCollider)
        {
            return ColliderCovers(aoe.m_useCollider, feet, head);
        }

        if (aoe.m_radius <= 0f)
        {
            return false;
        }

        return DistancePointSegment(aoe.transform.position, feet, head)
            <= aoe.m_radius + BodyRadius;
    }

    private static bool ColliderCovers(Collider collider, Vector3 feet, Vector3 head)
    {
        if (!collider || !collider.enabled || !collider.gameObject.activeInHierarchy)
        {
            return false;
        }

        var sphere = collider as SphereCollider;
        if (sphere)
        {
            Vector3 center = sphere.transform.TransformPoint(sphere.center);
            Vector3 scale = sphere.transform.lossyScale;
            float worldRadius =
                sphere.radius
                * Mathf.Max(Mathf.Abs(scale.x), Mathf.Max(Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
            return DistancePointSegment(center, feet, head) <= worldRadius + BodyRadius;
        }

        Bounds bounds = collider.bounds;
        float limit = BodyRadius * BodyRadius;
        Vector3 mid = (feet + head) * 0.5f;
        return bounds.SqrDistance(feet) <= limit
            || bounds.SqrDistance(mid) <= limit
            || bounds.SqrDistance(head) <= limit;
    }

    private static bool IsFireAoe(Aoe aoe)
    {
        if (aoe.m_damage.m_fire > 0f)
        {
            return true;
        }

        // A Burning Aoe that also deals damage hurts the dwarf; a status-only
        // Aoe (no damage) is not a damage source.
        return aoe.m_damage.m_damage > 0f
            && !string.IsNullOrEmpty(aoe.m_statusEffect)
            && aoe.m_statusEffect.IndexOf("Burning", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    // The Burning marker of the braziers (EffectArea, type Burning). Game
    // code: EffectArea.CustomFixedUpdate only adds a status when m_statusEffect
    // is set; the brazier leaves it empty. This area does no damage. It is
    // shown in yellow, not counted as a danger.
    internal static bool IsInBurningArea(Vector3 groundPoint)
    {
        if (s_mask == int.MinValue)
        {
            s_mask = LayerMask.GetMask("character_trigger");
        }

        if (s_mask == 0)
        {
            s_mask = ~0;
        }

        Vector3 feet = groundPoint + Vector3.up * BodyLow;
        Vector3 head = groundPoint + Vector3.up * BodyHigh;
        int count = Physics.OverlapCapsuleNonAlloc(
            feet,
            head,
            BodyRadius,
            s_hits,
            s_mask,
            QueryTriggerInteraction.Collide
        );

        for (int i = 0; i < count; i++)
        {
            Collider collider = s_hits[i];
            if (!collider)
            {
                continue;
            }

            EffectArea area = collider.GetComponent<EffectArea>();
            if (!area)
            {
                area = collider.GetComponentInParent<EffectArea>();
            }

            if (
                area
                && area.isActiveAndEnabled
                && (area.m_type & EffectArea.Type.Burning) != EffectArea.Type.None
            )
            {
                return true;
            }
        }

        return false;
    }

    internal static int ActiveFires(out float minRadius, out float maxRadius)
    {
        int count = 0;
        minRadius = float.MaxValue;
        maxRadius = 0f;

        List<Fire> fires = Fire.s_fires;
        for (int i = 0; i < fires.Count; i++)
        {
            Fire fire = fires[i];
            if (!fire || !fire.isActiveAndEnabled || fire.m_dotRadius <= 0f)
            {
                continue;
            }

            count++;
            minRadius = Mathf.Min(minRadius, fire.m_dotRadius);
            maxRadius = Mathf.Max(maxRadius, fire.m_dotRadius);
        }

        List<IMonoUpdater> aoes = Aoe.Instances;
        for (int i = 0; i < aoes.Count; i++)
        {
            Aoe aoe = aoes[i] as Aoe;
            if (!aoe || !aoe.isActiveAndEnabled || !aoe.m_hitCharacters || !IsFireAoe(aoe))
            {
                continue;
            }

            float radius = AoeRadius(aoe);
            if (radius <= 0f)
            {
                continue;
            }

            count++;
            minRadius = Mathf.Min(minRadius, radius);
            maxRadius = Mathf.Max(maxRadius, radius);
        }

        if (count == 0)
        {
            minRadius = 0f;
        }

        return count;
    }

    private static float AoeRadius(Aoe aoe)
    {
        if (aoe.m_useTriggers)
        {
            Collider trigger = aoe.GetComponent<Collider>();
            var sphere = trigger as SphereCollider;
            if (sphere)
            {
                Vector3 scale = sphere.transform.lossyScale;
                return sphere.radius
                    * Mathf.Max(
                        Mathf.Abs(scale.x),
                        Mathf.Max(Mathf.Abs(scale.y), Mathf.Abs(scale.z))
                    );
            }

            if (trigger)
            {
                return trigger.bounds.extents.magnitude;
            }

            return 0f;
        }

        if (aoe.m_useCollider)
        {
            return aoe.m_useCollider.bounds.extents.magnitude;
        }

        return aoe.m_radius;
    }

    private static float DistancePointSegment(Vector3 point, Vector3 a, Vector3 b)
    {
        Vector3 ab = b - a;
        float t = Vector3.Dot(point - a, ab) / Mathf.Max(ab.sqrMagnitude, 0.0001f);
        t = Mathf.Clamp01(t);
        return Vector3.Distance(point, a + ab * t);
    }

    private static readonly Collider[] s_hits = new Collider[64];
    private static int s_mask = int.MinValue;
}
