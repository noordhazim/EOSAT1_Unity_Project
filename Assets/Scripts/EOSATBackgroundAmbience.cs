using System.Collections;
using UnityEngine;

// Use the manually created BackgroundMusic source if it exists. Only manage EOSAT audio.
[DisallowMultipleComponent]
public sealed class EOSATBackgroundAmbience : MonoBehaviour
{
    private static EOSATBackgroundAmbience active;
    private AudioSource ambience, warning;
    private AudioListener fallback;
    private EOSATWarningSystem warningSystem;
    private float nextCheck;
    private const float AmbienceVolume = .55f;
    private const float WarningVolume = .24f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() { active = null; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (active != null) return;
        GameObject host = new GameObject("EOSAT Background Ambience (runtime)");
        DontDestroyOnLoad(host);
        active = host.AddComponent<EOSATBackgroundAmbience>();
    }

    private IEnumerator Start()
    {
        while (FindFirstObjectByType<EOSATUnifiedReplay>() == null) yield return null;
        // Wait for the scene's AudioSources to initialize.
        yield return null;
        AudioClip cabin = Resources.Load<AudioClip>("EOSATAudio/SpaceCabinAmbience");
        AudioClip alarm = Resources.Load<AudioClip>("EOSATAudio/WarningChime");
        if (cabin == null || alarm == null)
            Debug.LogError("EOSAT audio: missing SpaceCabinAmbience or WarningChime in Resources/EOSATAudio.");
        if (cabin != null)
        {
            // Prefer the manual source already confirmed audible on the user's setup.
            AudioSource[] sources = FindObjectsByType<AudioSource>(FindObjectsSortMode.None);
            foreach (AudioSource item in sources)
                if (item.gameObject.name == "BackgroundMusic" && item.isActiveAndEnabled)
                { ambience = item; break; }
            if (ambience == null)
                foreach (AudioSource item in sources)
                    if (IsEOSATAmbience(item) && item.isActiveAndEnabled)
                    { ambience = item; break; }
            if (ambience == null) ambience = gameObject.AddComponent<AudioSource>();
            foreach (AudioSource item in sources)
            {
                if (item == ambience || !IsEOSATAmbience(item)) continue;
                item.Stop();
                item.playOnAwake = false;
            }
            Configure(ambience, cabin, AmbienceVolume);
        }
        if (alarm != null)
        {
            warning = gameObject.AddComponent<AudioSource>();
            Configure(warning, alarm, WarningVolume);
        }
        EnsureListener();
        if (ambience != null) ambience.Play();
        Debug.Log("EOSAT audio: rebalanced space ambience and warning chime ready; manual BackgroundMusic reused if present.");
    }

    private static bool IsEOSATAmbience(AudioSource source)
    {
        if (source == null) return false;
        if (source.gameObject.name == "BackgroundMusic") return true;
        if (source.clip == null) return false;
        string name = source.clip.name;
        return name == "EOSAT_Deep_Space_Ambience" || name == "DeepSpaceAmbience" || name == "SpaceCabinAmbience";
    }

    private static void Configure(AudioSource source, AudioClip clip, float volume)
    {
        source.Stop();
        source.playOnAwake = false;
        source.clip = clip;
        source.loop = true;
        source.spatialBlend = 0f;
        source.volume = volume;
        source.mute = false;
        source.pitch = 1f;
        source.dopplerLevel = 0f;
        source.priority = 32;
        source.ignoreListenerPause = true;
    }

    private void Update()
    {
        if (Time.unscaledTime >= nextCheck)
        {
            nextCheck = Time.unscaledTime + .5f;
            if (ambience != null || warning != null) EnsureListener();
            if (warningSystem == null) warningSystem = FindFirstObjectByType<EOSATWarningSystem>();
        }
        // The explicit Test Warning System mode owns the sound, not the pulse phase.
        // Restore Normal Orbit clears the test, and the loop stops immediately.
        bool test = warningSystem != null && warningSystem.isActiveAndEnabled && warningSystem.IsTestActive;
        if (warning != null)
        {
            if (test && !warning.isPlaying) warning.Play();
            else if (!test && warning.isPlaying) warning.Stop();
        }
    }

    private void EnsureListener()
    {
        bool external = false;
        foreach (AudioListener listener in FindObjectsByType<AudioListener>(FindObjectsSortMode.None))
            if (listener != fallback && listener.isActiveAndEnabled) { external = true; break; }
        if (!external && fallback == null) fallback = gameObject.AddComponent<AudioListener>();
        if (fallback != null) fallback.enabled = !external;
    }

    private void OnDestroy()
    {
        if (ambience != null) ambience.Stop();
        if (warning != null) warning.Stop();
        if (active == this) active = null;
    }
}
