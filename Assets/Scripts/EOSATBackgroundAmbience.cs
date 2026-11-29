using System.Collections;
using UnityEngine;

// Original non-spatial background audio. No scene or HUD changes.
[DisallowMultipleComponent]
public sealed class EOSATBackgroundAmbience : MonoBehaviour
{
    private static EOSATBackgroundAmbience active;
    private AudioSource source;
    private AudioListener fallback;
    private const string ClipPath = "EOSATAudio/DeepSpaceAmbience";
    private float nextListenerCheck;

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
        // Wait for scene setup rather than assuming replay exists at bootstrap.
        while (FindFirstObjectByType<EOSATUnifiedReplay>(FindObjectsInactive.Include) == null)
            yield return new WaitForSecondsRealtime(.5f);
        AudioClip clip = Resources.Load<AudioClip>(ClipPath);
        if (clip == null)
        {
            Debug.LogError("EOSAT ambience: missing Resources/" + ClipPath);
            yield break;
        }
        if (clip.loadState == AudioDataLoadState.Unloaded) clip.LoadAudioData();
        float deadline = Time.realtimeSinceStartup + 10f;
        while (clip.loadState == AudioDataLoadState.Loading && Time.realtimeSinceStartup < deadline)
            yield return null;
        if (clip.loadState != AudioDataLoadState.Loaded)
        {
            Debug.LogError("EOSAT ambience: clip not loaded: " + clip.loadState);
            yield break;
        }
        source = gameObject.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.clip = clip;
        source.loop = true;
        source.spatialBlend = 0f;
        source.volume = .85f;
        source.mute = false;
        source.pitch = 1f;
        source.dopplerLevel = 0f;
        source.priority = 32;
        source.ignoreListenerPause = true;
        EnsureListener();
        source.Play();
        yield return new WaitForSecondsRealtime(1f);
        Debug.Log("EOSAT ambience: playing=" + source.isPlaying +
            ", clip=" + clip.name + ", volume=" + source.volume +
            ", listener volume=" + AudioListener.volume +
            ", output sample rate=" + AudioSettings.outputSampleRate +
            ". If silent, check Game view Mute Audio and Windows output device.");
    }

    private void Update()
    {
        if (source == null || Time.unscaledTime < nextListenerCheck) return;
        nextListenerCheck = Time.unscaledTime + .5f;
        EnsureListener();
    }

    private void EnsureListener()
    {
        bool external = false;
        foreach (AudioListener listener in FindObjectsByType<AudioListener>(FindObjectsSortMode.None))
        {
            if (listener != fallback && listener.isActiveAndEnabled) { external = true; break; }
        }
        // Existing enabled listeners always take priority. Never change their settings.
        if (!external && fallback == null)
        {
            fallback = gameObject.AddComponent<AudioListener>();
            Debug.Log("EOSAT ambience: enabled temporary listener (no active scene listener).");
        }
        if (fallback != null) fallback.enabled = !external;
    }

    private void OnDestroy() { if (active == this) active = null; }
}
