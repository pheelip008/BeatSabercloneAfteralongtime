// Arrow.cs
//
// An arrow in flight: plain ballistics with a swept ray each frame, so a fast arrow never passes
// through a thin target. It sticks where it lands and reports the score to ArcheryGame.
// The arrow's origin is the nock; +Z points to the tip.
//
using UnityEngine;
using Unity.XR.CoreUtils;

public class Arrow : MonoBehaviour
{
    [Tooltip("Arrowhead point (set by the builder).")]
    public Transform tip;
    public float gravity = 9.81f;
    public float maxFlightSeconds = 6f;
    [Tooltip("How deep the head sinks into what it hits.")]
    public float penetration = 0.06f;
    public TrailRenderer trail;

    public bool Flying { get; private set; }

    Vector3 velocity;
    float flightTime;
    ArcheryGame game;
    static Transform playerRig;

    Vector3 TipPosition => tip ? tip.position : transform.position + transform.forward * 0.75f;

    /// <summary>Sitting on the string: no flight, no trail.</summary>
    public void Hold()
    {
        Flying = false;
        if (trail) trail.emitting = false;
    }

    public void Launch(Vector3 v, ArcheryGame g)
    {
        velocity = v;
        game = g;
        flightTime = 0f;
        Flying = true;
        if (trail) { trail.Clear(); trail.emitting = true; }

        if (!playerRig)
        {
            var origin = FindAnyObjectByType<XROrigin>();
            if (origin) playerRig = origin.transform;
        }
    }

    void Update()
    {
        if (!Flying) return;

        float dt = Time.deltaTime;
        flightTime += dt;

        Vector3 tipBefore = TipPosition;
        velocity += Vector3.down * (gravity * dt);
        Vector3 step = velocity * dt;

        if (step.sqrMagnitude > 1e-8f &&
            Physics.Raycast(tipBefore, step.normalized, out RaycastHit hit, step.magnitude, ~0, QueryTriggerInteraction.Ignore) &&
            !(playerRig && hit.collider.transform.IsChildOf(playerRig)))
        {
            Land(hit);
            return;
        }

        transform.position += step;
        transform.rotation = Quaternion.LookRotation(velocity.normalized, Vector3.up);

        if (flightTime > maxFlightSeconds || transform.position.y < -10f)
        {
            if (game) game.ArrowMissed();
            Destroy(gameObject);
        }
    }

    void Land(RaycastHit hit)
    {
        Flying = false;
        if (trail) trail.emitting = false;

        Vector3 dir = velocity.normalized;
        transform.rotation = Quaternion.LookRotation(dir, Vector3.up);
        Vector3 tipOffset = TipPosition - transform.position;
        transform.position = hit.point + dir * penetration - tipOffset;

        var target = hit.collider.GetComponentInParent<ArcheryTarget>();
        int points = 0;
        if (target)
        {
            transform.SetParent(target.transform, true);   // a swaying target carries its arrows
            points = target.Score(hit.point);
            target.Wobble();
            Sfx.Play(points >= 10 ? Sfx.Kind.Bullseye : Sfx.Kind.TargetHit, hit.point);
            Fx.Burst(hit.point, new Color(0.95f, 0.8f, 0.45f), 14, 1.6f, 0.02f, 0.4f);
        }
        else
        {
            Sfx.Play(Sfx.Kind.ArrowHit, hit.point, 0.8f);
            Fx.Burst(hit.point, new Color(0.55f, 0.45f, 0.3f), 10, 1.2f, 0.02f, 0.4f);
        }

        if (game) game.ArrowLanded(this, points, hit.point);
    }
}
