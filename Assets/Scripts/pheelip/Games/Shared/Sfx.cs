// Sfx.cs
//
// Procedural sound kit for the 1MAP game scenes, so they need no audio files. Each sound is
// synthesised the first time it is played and then reused; playback goes through a small pool
// of 3D AudioSources.
//
//   Sfx.Play(Sfx.Kind.Block, hitPoint);
//
using System;
using System.Collections.Generic;
using UnityEngine;

public static class Sfx
{
    public enum Kind
    {
        Block, Clank, Hit, Hurt, EnemyDie, Swing, Telegraph, Spawn,
        BowDraw, BowRelease, ArrowHit, TargetHit, Bullseye, Start, GameOver
    }

    const int Rate = 44100;
    static readonly Dictionary<Kind, AudioClip> clips = new Dictionary<Kind, AudioClip>();
    static readonly List<AudioSource> pool = new List<AudioSource>();
    static int next;

    public static void Play(Kind kind, Vector3 position, float volume = 1f, float pitch = 1f)
    {
        var clip = Get(kind);
        var src = Source();
        if (!clip || !src) return;

        src.transform.position = position;
        src.pitch = pitch;
        src.PlayOneShot(clip, volume);
    }

    static AudioSource Source()
    {
        for (int i = pool.Count - 1; i >= 0; i--) if (!pool[i]) pool.RemoveAt(i);

        if (pool.Count < 12)
        {
            var go = new GameObject("p_Sfx");
            var s = go.AddComponent<AudioSource>();
            s.playOnAwake = false;
            s.spatialBlend = 1f;
            s.rolloffMode = AudioRolloffMode.Linear;
            s.minDistance = 1.5f;
            s.maxDistance = 40f;
            s.dopplerLevel = 0f;
            pool.Add(s);
            return s;
        }

        next = (next + 1) % pool.Count;
        return pool[next];
    }

    static AudioClip Get(Kind k)
    {
        if (clips.TryGetValue(k, out var c) && c) return c;
        c = Make(k);
        clips[k] = c;
        return c;
    }

    // ──────────────────────────────────────────────────────────────
    //  Synthesis
    // ──────────────────────────────────────────────────────────────

    static AudioClip Make(Kind k)
    {
        switch (k)
        {
            case Kind.Block:     return Build("block", 0.7f, (t, n) => Metal(t, 430f, 5f) + n.Burst(t, 0.012f) * 0.8f);
            case Kind.Clank:     return Build("clank", 0.3f, (t, n) => Metal(t, 1150f, 14f) * 0.8f + n.Burst(t, 0.006f) * 0.5f);
            case Kind.Hit:       return Build("hit", 0.35f, (t, n) => Thump(t, 170f, 55f, 9f) + n.Low(0.35f) * Env(t, 0.002f, 0.08f) * 0.9f);
            case Kind.Hurt:      return Build("hurt", 0.55f, (t, n) => Thump(t, 95f, 40f, 6f) + n.Low(0.2f) * Env(t, 0.004f, 0.18f) * 0.7f);
            case Kind.EnemyDie:  return Build("die", 1.1f, (t, n) => Sweep(t, 520f, 70f, 1.1f) * Env(t, 0.01f, 0.6f) + n.Low(0.15f) * Env(t, 0.01f, 0.5f) * 0.6f);
            case Kind.Swing:     return Build("swing", 0.32f, (t, n) => n.Band(0.12f) * Bell(t, 0.13f, 0.09f));
            case Kind.Telegraph: return Build("tele", 0.28f, (t, n) => Mathf.Sin(2f * Mathf.PI * (700f * t + 900f * t * t)) * Env(t, 0.005f, 0.12f) * 0.6f);
            case Kind.Spawn:     return Build("spawn", 0.9f, (t, n) => Sweep(t, 90f, 360f, 0.9f) * Env(t, 0.15f, 0.45f) * 0.7f + n.Band(0.05f) * Env(t, 0.2f, 0.4f) * 0.5f);
            case Kind.BowDraw:   return Build("draw", 0.55f, (t, n) => n.Low(0.08f) * (0.6f + 0.4f * Mathf.Sin(t * 90f)) * Env(t, 0.05f, 0.3f) * 0.7f);
            case Kind.BowRelease:return Build("twang", 0.5f, (t, n) => Pluck(t, 98f) + n.Burst(t, 0.01f) * 0.4f);
            case Kind.ArrowHit:  return Build("thunk", 0.22f, (t, n) => Thump(t, 240f, 120f, 25f) + n.Low(0.3f) * Env(t, 0.001f, 0.03f) * 0.6f);
            case Kind.TargetHit: return Build("thock", 0.3f, (t, n) => Thump(t, 330f, 180f, 18f) + n.Low(0.5f) * Env(t, 0.001f, 0.04f) * 0.7f);
            case Kind.Bullseye:  return Build("chime", 0.8f, (t, n) => Chime(t, 1046.5f, 0f) + Chime(t, 1318.5f, 0.07f) + Chime(t, 1568f, 0.14f));
            case Kind.Start:     return Build("start", 0.4f, (t, n) => Tone(t, t < 0.16f ? 660f : 990f) * Env(t, 0.005f, 0.3f) * 0.5f);
            case Kind.GameOver:  return Build("over", 1.0f, (t, n) => Tone(t, t < 0.3f ? 523f : t < 0.6f ? 415f : 330f) * Env(t, 0.01f, 0.9f) * 0.5f);
            default:             return null;
        }
    }

    sealed class Noise
    {
        readonly System.Random rng;
        float low, band1, band2;
        public Noise(int seed) { rng = new System.Random(seed); }
        public float White() => (float)(rng.NextDouble() * 2.0 - 1.0);
        public float Low(float k) { low += (White() - low) * k; return low * 2.5f; }
        public float Band(float k)
        {
            band1 += (White() - band1) * k;
            band2 += (band1 - band2) * k;
            return (band1 - band2) * 6f;
        }
        public float Burst(float t, float tau) => White() * Mathf.Exp(-t / tau);
    }

    static AudioClip Build(string name, float seconds, Func<float, Noise, float> f)
    {
        int n = Mathf.CeilToInt(seconds * Rate);
        var data = new float[n];
        var noise = new Noise(name.GetHashCode());

        float peak = 0.0001f;
        for (int i = 0; i < n; i++)
        {
            float v = f(i / (float)Rate, noise);
            data[i] = v;
            peak = Mathf.Max(peak, Mathf.Abs(v));
        }

        // Normalise, and fade the last 10 ms so nothing clicks.
        float gain = 0.9f / peak;
        int fade = Mathf.Min(n, Rate / 100);
        for (int i = 0; i < n; i++)
        {
            float g = i > n - fade ? (n - i) / (float)fade : 1f;
            data[i] *= gain * g;
        }

        var clip = AudioClip.Create("p_" + name, n, 1, Rate, false);
        clip.SetData(data, 0);
        return clip;
    }

    static float Env(float t, float attack, float decay) =>
        (t < attack ? t / attack : 1f) * Mathf.Exp(-Mathf.Max(0f, t - attack) / decay);

    static float Bell(float t, float centre, float width)
    {
        float x = (t - centre) / width;
        return Mathf.Exp(-x * x);
    }

    static float Tone(float t, float f) => Mathf.Sin(2f * Mathf.PI * f * t) + 0.3f * Mathf.Sin(4f * Mathf.PI * f * t);

    // Inharmonic partials with their own decay: a struck metal plate.
    static float Metal(float t, float f, float decay)
    {
        return Mathf.Sin(2f * Mathf.PI * f * t) * Mathf.Exp(-t * decay)
             + 0.7f * Mathf.Sin(2f * Mathf.PI * f * 2.76f * t) * Mathf.Exp(-t * decay * 1.6f)
             + 0.5f * Mathf.Sin(2f * Mathf.PI * f * 5.40f * t) * Mathf.Exp(-t * decay * 2.4f)
             + 0.3f * Mathf.Sin(2f * Mathf.PI * f * 8.93f * t) * Mathf.Exp(-t * decay * 3.5f);
    }

    // A pitch-dropping sine: a body blow.
    static float Thump(float t, float from, float to, float decay)
    {
        float f = to + (from - to) * Mathf.Exp(-t * 18f);
        return Mathf.Sin(2f * Mathf.PI * f * t) * Mathf.Exp(-t * decay);
    }

    static float Sweep(float t, float from, float to, float length)
    {
        float k = Mathf.Clamp01(t / length);
        float phase = 2f * Mathf.PI * (from * t + (to - from) * t * k * 0.5f);
        return Mathf.Sin(phase) + 0.35f * Mathf.Sign(Mathf.Sin(phase * 0.5f)) * 0.5f;
    }

    // A plucked string: harmonics that die fastest at the top.
    static float Pluck(float t, float f)
    {
        float s = 0f;
        for (int h = 1; h <= 6; h++)
            s += Mathf.Sin(2f * Mathf.PI * f * h * t) * Mathf.Exp(-t * (6f + h * 5f)) / h;
        return s;
    }

    static float Chime(float t, float f, float delay)
    {
        if (t < delay) return 0f;
        float u = t - delay;
        return (Mathf.Sin(2f * Mathf.PI * f * u) + 0.25f * Mathf.Sin(2f * Mathf.PI * f * 3f * u)) * Mathf.Exp(-u * 5f) * 0.5f;
    }
}
