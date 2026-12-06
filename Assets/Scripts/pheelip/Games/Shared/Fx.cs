// Fx.cs
//
// One shared particle system for sparks, dust and bursts in the 1MAP game scenes.
// The game scripts hand it a material (ArenaGame / ArcheryGame "Fx Material"); a material
// referenced by the scene is what keeps its shader in a build.
//
//   Fx.Burst(point, Color.yellow, count: 30, speed: 4f);
//
using UnityEngine;

public static class Fx
{
    public static Material material;
    static ParticleSystem system;

    public static void Burst(Vector3 position, Color color, int count = 24, float speed = 3f,
                             float size = 0.03f, float life = 0.5f)
    {
        var ps = System();
        if (!ps) return;

        var ep = new ParticleSystem.EmitParams();
        for (int i = 0; i < count; i++)
        {
            ep.position = position;
            ep.velocity = Random.onUnitSphere * (speed * Random.Range(0.35f, 1f));
            ep.startColor = color;
            ep.startSize = size * Random.Range(0.6f, 1.4f);
            ep.startLifetime = life * Random.Range(0.6f, 1.25f);
            ps.Emit(ep, 1);
        }
    }

    static ParticleSystem System()
    {
        if (system) return system;
        if (!material) return null;

        var go = new GameObject("p_Fx");
        system = go.AddComponent<ParticleSystem>();
        system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = system.main;
        main.playOnAwake = false;
        main.loop = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 1500;
        main.gravityModifier = 0.7f;
        main.startSpeed = 0f;

        var emission = system.emission;
        emission.enabled = false;
        var shape = system.shape;
        shape.enabled = false;

        var fade = system.colorOverLifetime;
        fade.enabled = true;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                  new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 0.5f), new GradientAlphaKey(0f, 1f) });
        fade.color = g;

        var shrink = system.sizeOverLifetime;
        shrink.enabled = true;
        shrink.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0.1f));

        var renderer = go.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = material;
        renderer.renderMode = ParticleSystemRenderMode.Billboard;

        system.Play();
        return system;
    }
}
