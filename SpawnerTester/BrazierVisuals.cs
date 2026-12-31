namespace SpawnerTester;

// Hides the visual and sound effects of braziers, and the burning effect on
// creatures. Fire damage and the burning status stay on.
internal static class BrazierVisuals
{
    // An EffectList with no entries: used while a burning visual is skipped.
    internal static readonly EffectList EmptyEffects = new EffectList
    {
        m_effectPrefabs = new EffectList.EffectData[0]
    };

    private static bool s_hidden;
    private static readonly List<ParticleSystem> s_particles = new();
    private static readonly List<ParticleSystemRenderer> s_renderers = new();
    private static readonly List<Light> s_lights = new();
    private static readonly List<AudioSource> s_audio = new();
    private static readonly HashSet<Transform> s_roots = new();

    // Applies a changed option to the braziers that are already in the world.
    internal static void Sync()
    {
        bool hide = Mod.RemoveBrazierEffects.Value;
        if (hide == s_hidden)
        {
            return;
        }

        s_hidden = hide;
        if (hide)
        {
            HideLoaded();
            HideBurning();
        }
        else
        {
            ShowAll();
            ShowBurning();
        }
    }

    // Puts every hidden brazier and burning effect back, whatever the option
    // says. Used when the mod is turned off.
    internal static void Restore()
    {
        if (!s_hidden)
        {
            return;
        }

        s_hidden = false;
        ShowAll();
        ShowBurning();
    }

    // True while the option is on: the status effect must not spawn its fire
    // effect on the creature. The status and its damage are not touched.
    internal static bool HideBurningEffect(StatusEffect effect)
    {
        return s_hidden && effect != null && effect.m_nameHash == SEMan.s_statusEffectBurning;
    }

    // A brazier can load after the option was turned on: hide its effects too.
    // The ceiling brazier has an Aoe, not a Fire, so both lists are read.
    internal static void HideLoaded()
    {
        if (!s_hidden)
        {
            return;
        }

        int before = s_roots.Count;

        List<IMonoUpdater> aoes = Aoe.Instances;
        for (int i = 0; i < aoes.Count; i++)
        {
            Aoe aoe = aoes[i] as Aoe;
            if (aoe)
            {
                HideRoot(aoe.transform);
            }
        }

        List<Fire> fires = Fire.s_fires;
        for (int i = 0; i < fires.Count; i++)
        {
            Fire fire = fires[i];
            if (fire)
            {
                HideRoot(fire.transform);
            }
        }

        int added = s_roots.Count - before;
        if (added > 0)
        {
            Mod.Log.LogInfo(
                "[Visuals] hidden " + added + " brazier roots (" + s_roots.Count + " total)."
            );
        }
    }

    private static void HideRoot(Transform child)
    {
        if (!child)
        {
            return;
        }

        Transform root = child;
        while (root.parent != null)
        {
            root = root.parent;
        }

        if (root.name.IndexOf("brazier", StringComparison.OrdinalIgnoreCase) < 0)
        {
            return;
        }

        if (!s_roots.Add(root))
        {
            return;
        }

        Hide(root);
    }

    private static void Hide(Transform root)
    {
        foreach (ParticleSystem particles in root.GetComponentsInChildren<ParticleSystem>(true))
        {
            if (!particles)
            {
                continue;
            }

            if (!s_particles.Contains(particles))
            {
                s_particles.Add(particles);
            }

            ParticleSystem.EmissionModule emission = particles.emission;
            emission.enabled = false;
            particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            ParticleSystemRenderer renderer = particles.GetComponent<ParticleSystemRenderer>();
            if (renderer)
            {
                if (!s_renderers.Contains(renderer))
                {
                    s_renderers.Add(renderer);
                }

                renderer.enabled = false;
            }
        }

        foreach (Light light in root.GetComponentsInChildren<Light>(true))
        {
            if (!light)
            {
                continue;
            }

            if (!s_lights.Contains(light))
            {
                s_lights.Add(light);
            }

            light.enabled = false;
        }

        foreach (AudioSource audio in root.GetComponentsInChildren<AudioSource>(true))
        {
            if (!audio)
            {
                continue;
            }

            if (!s_audio.Contains(audio))
            {
                s_audio.Add(audio);
            }

            audio.Stop();
            audio.enabled = false;
        }
    }

    private static void HideBurning()
    {
        ApplyBurning(remove: true);
    }

    private static void ShowBurning()
    {
        ApplyBurning(remove: false);
    }

    // Removes or recreates the visible burning effect on every burning
    // creature. The status effect and its damage ticks are not changed.
    private static void ApplyBurning(bool remove)
    {
        int count = 0;
        List<Character> characters = Character.s_characters;
        for (int i = 0; i < characters.Count; i++)
        {
            Character character = characters[i];
            if (!character || character.m_seman == null)
            {
                continue;
            }

            List<StatusEffect> effects = character.m_seman.m_statusEffects;
            for (int j = 0; j < effects.Count; j++)
            {
                StatusEffect effect = effects[j];
                if (effect && effect.m_nameHash == SEMan.s_statusEffectBurning)
                {
                    if (remove)
                    {
                        effect.RemoveStartEffects();
                    }
                    else
                    {
                        effect.TriggerStartEffects();
                    }

                    count++;
                }
            }
        }

        if (count > 0)
        {
            Mod.Log.LogInfo(
                "[Visuals] "
                    + (remove ? "removed" : "restored")
                    + " the burning effect on "
                    + count
                    + " creature(s)."
            );
        }
    }

    private static void ShowAll()
    {
        int count = s_roots.Count;

        foreach (ParticleSystem particles in s_particles)
        {
            if (!particles)
            {
                continue;
            }

            ParticleSystem.EmissionModule emission = particles.emission;
            emission.enabled = true;
            particles.Play();
        }

        foreach (ParticleSystemRenderer renderer in s_renderers)
        {
            if (renderer)
            {
                renderer.enabled = true;
            }
        }

        foreach (Light light in s_lights)
        {
            if (light)
            {
                light.enabled = true;
            }
        }

        foreach (AudioSource audio in s_audio)
        {
            if (audio)
            {
                audio.enabled = true;
            }
        }

        s_particles.Clear();
        s_renderers.Clear();
        s_lights.Clear();
        s_audio.Clear();
        s_roots.Clear();

        if (count > 0)
        {
            Mod.Log.LogInfo("[Visuals] restored " + count + " brazier roots.");
        }
    }
}
