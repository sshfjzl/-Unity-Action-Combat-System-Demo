using UnityEngine;

/// <summary>一次可被主动停止的音效播放。延迟播放尚未开始时也可以取消。</summary>
public sealed class CombatAudioPlayback
{
    private GameObject gameObject;
    private AudioSource source;

    internal CombatAudioPlayback(GameObject gameObject, AudioSource source)
    {
        this.gameObject = gameObject;
        this.source = source;
    }

    public void Stop()
    {
        if (gameObject == null) return;
        if (source != null) source.Stop();
        Object.Destroy(gameObject);
        gameObject = null;
        source = null;
    }
}

/// <summary>战斗音效的轻量播放入口。使用 PlayClipAtPoint，不要求角色额外挂 AudioSource。</summary>
public static class CombatAudio
{
    public static void Play(AudioClip clip, Vector3 position, float volume = 1f, float pitch = 1f)
    {
        if (clip == null || volume <= 0f) return;
        GameObject go = new GameObject("Combat Audio");
        go.transform.position = position;
        AudioSource source = go.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.spatialBlend = 1f;
        source.volume = volume;
        source.pitch = Mathf.Clamp(pitch, -3f, 3f);
        source.clip = clip;
        source.Play();
        Object.Destroy(go, clip.length / Mathf.Max(0.01f, Mathf.Abs(source.pitch)) + 0.1f);
    }

    public static CombatAudioPlayback PlayDelayed(AudioClip clip, Vector3 position, float delay, float volume = 1f, float pitch = 1f)
    {
        if (clip == null || volume <= 0f) return null;
        GameObject go = new GameObject("Combat Audio Delayed");
        go.transform.position = position;
        AudioSource source = go.AddComponent<AudioSource>();
        source.playOnAwake = false; source.spatialBlend = 1f;
        source.volume = volume; source.pitch = Mathf.Clamp(pitch, -3f, 3f); source.clip = clip;
        float safeDelay = Mathf.Max(0f, delay);
        source.PlayDelayed(safeDelay);
        Object.Destroy(go, safeDelay + clip.length / Mathf.Max(0.01f, Mathf.Abs(source.pitch)) + 0.1f);
        return new CombatAudioPlayback(go, source);
    }
}
