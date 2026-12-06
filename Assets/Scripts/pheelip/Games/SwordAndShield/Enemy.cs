// Enemy.cs
//
// The sparring sentinel for the sword & shield scene.
//
//   rise -> approach -> telegraph -> strike -> opening -> telegraph -> ... -> defeated
//
//   Telegraph  A red ring appears where the blow will land -- high, middle or low, on your left
//              or your right -- and shrinks. The blow lands when the ring closes. Put the shield
//              (or the sword) in the ring to block.
//   Opening    After each blow the core glows gold. A sword hit counts only then; at any other
//              moment it clanks off the armour. Block, then strike: one hit per opening, three
//              to win.
//
// Blocks and hits come from Weapon (Blade / Shield), so any held object can be a sword or a
// shield. Every outcome is raised through OnEvent for ArenaGame to score and log.
//
using System;
using UnityEngine;

[RequireComponent(typeof(Rigidbody))]
public class Enemy : MonoBehaviour
{
    public enum State { Rising, Approach, Telegraph, Strike, Opening, Stagger, Dying }
    public enum Height { High, Middle, Low }

    [Header("Parts (set by the builder)")]
    [Tooltip("Visual root that bobs and leans.")]
    public Transform body;
    [Tooltip("Shoulder. Its +Z points along the arm to the weapon tip.")]
    public Transform weaponPivot;
    public Transform weaponTip;
    [Tooltip("Eyes and core: red = threat, gold = opening, white = hit.")]
    public Renderer[] glowRenderers;
    [Tooltip("Shown where the blow will land. Its +Z is the ring's facing.")]
    public Transform telegraphRing;
    public Renderer telegraphRenderer;
    public Collider hurtbox;

    [Header("Tuning")]
    public int maxHealth = 3;
    public float moveSpeed = 1.2f;
    [Tooltip("Horizontal distance kept from the player's head while fighting.")]
    public float fightDistance = 1.35f;
    public float telegraphSeconds = 1.1f;
    public float strikeSeconds = 0.16f;
    public float openingSeconds = 1.5f;
    [Tooltip("Extra opening after a blocked blow, so blocking pays.")]
    public float blockBonusSeconds = 0.6f;
    [Tooltip("Minimum sword tip speed (m/s) for a hit to count.")]
    public float minSwingSpeed = 1.0f;
    [Tooltip("A shield or sword this close to the blow's path blocks it.")]
    public float blockRadius = 0.17f;

    [Header("Glow (HDR)")]
    [ColorUsage(false, true)] public Color idleGlow = new Color(1.4f, 0.25f, 0.1f);
    [ColorUsage(false, true)] public Color threatGlow = new Color(5f, 0.6f, 0.25f);
    [ColorUsage(false, true)] public Color openingGlow = new Color(4f, 2.8f, 0.45f);
    [ColorUsage(false, true)] public Color flashGlow = new Color(6f, 6f, 6f);
    [ColorUsage(false, true)] public Color ringGlow = new Color(4f, 0.35f, 0.2f);

    [HideInInspector] public Transform player;   // the head, set by ArenaGame

    /// <summary>(enemy, event, detail). Events: blocked, parried, hit_player, damaged, clank, defeated.</summary>
    public event Action<Enemy, string, string> OnEvent;

    public State Current { get; private set; }
    public int Health { get; private set; }
    public Height AttackHeight { get; private set; }
    /// <summary>-1 = the player's left, +1 = the player's right.</summary>
    public int AttackSide { get; private set; }
    public string AttackLabel => AttackHeight.ToString().ToLowerInvariant() + "-" + (AttackSide < 0 ? "left" : "right");

    float stateTime, stateLength;
    float groundY;
    int lastSlot = -1;
    Vector3 strikePoint;
    Quaternion restLocal, strikeFrom;
    Vector3 bodyBaseLocal, ringBaseScale = Vector3.one;
    Vector3 knock;
    float flashUntil, nextHitTime;
    MaterialPropertyBlock mpb;
    readonly Collider[] overlap = new Collider[24];

    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int EmissionId = Shader.PropertyToID("_EmissionColor");

    // ──────────────────────────────────────────────────────────────

    void Awake()
    {
        var rb = GetComponent<Rigidbody>();
        rb.isKinematic = true;   // moved by script; kinematic so the sword's trigger hits register
        rb.useGravity = false;

        if (!hurtbox) hurtbox = GetComponent<Collider>();
        if (body) bodyBaseLocal = body.localPosition;
        if (weaponPivot) restLocal = weaponPivot.localRotation;
        if (telegraphRing)
        {
            ringBaseScale = telegraphRing.localScale;
            telegraphRing.gameObject.SetActive(false);
        }
        mpb = new MaterialPropertyBlock();
    }

    void Start()
    {
        Health = maxHealth;
        groundY = transform.position.y;
        SetState(State.Rising, 1.0f);
        if (body) body.localScale = Vector3.one * 0.01f;
        Sfx.Play(Sfx.Kind.Spawn, transform.position + Vector3.up, 0.8f);
        Fx.Burst(transform.position + Vector3.up * 0.3f, new Color(1f, 0.45f, 0.2f), 40, 2.5f, 0.05f, 0.9f);
    }

    void Update()
    {
        if (!player) return;
        stateTime += Time.deltaTime;

        Vector3 toPlayer = player.position - transform.position;
        toPlayer.y = 0f;
        float dist = toPlayer.magnitude;
        Vector3 dir = dist > 1e-3f ? toPlayer / dist : transform.forward;

        if (Current != State.Dying)
        {
            float turn = Current == State.Strike ? 60f : 240f;
            transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(dir, Vector3.up), turn * Time.deltaTime);
        }

        switch (Current)
        {
            case State.Rising:
                if (body) body.localScale = Vector3.one * Mathf.Max(0.01f, BackOut(Mathf.Clamp01(stateTime / stateLength)));
                if (Done) SetState(State.Approach, 0f);
                break;

            case State.Approach:
                Move(dir, dist > fightDistance ? 1f : 0f);
                if (dist <= fightDistance + 0.05f) BeginTelegraph();
                break;

            case State.Telegraph:
                KeepDistance(dir, dist);
                Telegraph();
                break;

            case State.Strike:
                Strike();
                break;

            case State.Opening:
                KeepDistance(dir, dist);
                if (weaponPivot)
                    weaponPivot.localRotation = Quaternion.Slerp(weaponPivot.localRotation, restLocal, 1f - Mathf.Exp(-6f * Time.deltaTime));
                if (Done) BeginTelegraph();
                break;

            case State.Stagger:
                if (Done) BeginTelegraph();
                break;

            case State.Dying:
                Dying();
                break;
        }

        Animate();
    }

    bool Done => stateTime >= stateLength;

    void SetState(State s, float length)
    {
        Current = s;
        stateTime = 0f;
        stateLength = length;
    }

    // ──────────────────────────────────────────────────────────────
    //  Movement
    // ──────────────────────────────────────────────────────────────

    void Move(Vector3 dir, float amount)
    {
        if (amount == 0f) return;
        Vector3 p = transform.position + dir * (moveSpeed * amount * Time.deltaTime);
        p.y = groundY;
        transform.position = p;
    }

    void KeepDistance(Vector3 dir, float dist)
    {
        if (dist > fightDistance + 0.35f) Move(dir, 1f);
        else if (dist < fightDistance - 0.4f) Move(dir, -0.6f);
    }

    // ──────────────────────────────────────────────────────────────
    //  Attack
    // ──────────────────────────────────────────────────────────────

    void BeginTelegraph()
    {
        int slot;
        do slot = UnityEngine.Random.Range(0, 6); while (slot == lastSlot);
        lastSlot = slot;
        AttackHeight = (Height)(slot / 2);
        AttackSide = slot % 2 == 0 ? -1 : 1;

        SetState(State.Telegraph, telegraphSeconds);
        AimStrikePoint();
        if (telegraphRing) telegraphRing.gameObject.SetActive(true);
        Sfx.Play(Sfx.Kind.Telegraph, strikePoint, 0.5f);
    }

    void AimStrikePoint()
    {
        Vector3 head = player.position;
        Vector3 toMe = transform.position - head;
        toMe.y = 0f;
        toMe = toMe.sqrMagnitude > 1e-4f ? toMe.normalized : -transform.forward;
        Vector3 right = Vector3.Cross(Vector3.up, toMe);   // the player's right, facing me

        float down = AttackHeight == Height.High ? 0.12f : AttackHeight == Height.Middle ? 0.45f : 0.78f;
        Vector3 p = head + toMe * 0.42f + right * (0.27f * AttackSide) + Vector3.down * down;
        p.y = Mathf.Max(p.y, groundY + 0.35f);
        strikePoint = p;
    }

    void Telegraph()
    {
        float k = Mathf.Clamp01(stateTime / stateLength);

        // Follow the head for most of the wind-up, then hold still so there is a target to block.
        if (k < 0.7f) AimStrikePoint();

        if (telegraphRing)
        {
            telegraphRing.position = strikePoint;
            Vector3 face = player.position - strikePoint;
            if (face.sqrMagnitude > 1e-4f) telegraphRing.rotation = Quaternion.LookRotation(face.normalized, Vector3.up);
            telegraphRing.localScale = ringBaseScale * Mathf.Lerp(2.8f, 1f, k * k * (3f - 2f * k));
            SetGlow(telegraphRenderer, ringGlow * (0.5f + 0.7f * k));
        }

        if (weaponPivot) weaponPivot.rotation = Quaternion.Slerp(weaponPivot.rotation, WindupRotation(), 1f - Mathf.Exp(-7f * Time.deltaTime));

        if (Done) BeginStrike();
    }

    Quaternion WindupRotation()
    {
        // Raised and drawn back, over the shoulder on the side the blow comes from.
        Vector3 w = Vector3.up * 1.0f - transform.forward * 0.4f + transform.right * (-AttackSide * 0.55f);
        return Quaternion.LookRotation(w.normalized, transform.forward);
    }

    Quaternion StrikeRotation()
    {
        Vector3 d = strikePoint - weaponPivot.position;
        if (d.sqrMagnitude < 1e-4f) d = transform.forward;
        return Quaternion.LookRotation(d.normalized, transform.up);
    }

    void BeginStrike()
    {
        SetState(State.Strike, strikeSeconds);
        if (weaponPivot) strikeFrom = weaponPivot.rotation;
        Sfx.Play(Sfx.Kind.Swing, weaponPivot ? weaponPivot.position : transform.position, 0.9f);
    }

    void Strike()
    {
        float k = Mathf.Clamp01(stateTime / stateLength);
        if (weaponPivot) weaponPivot.rotation = Quaternion.Slerp(strikeFrom, StrikeRotation(), k * k);
        if (Done) Resolve();
    }

    void Resolve()
    {
        if (telegraphRing) telegraphRing.gameObject.SetActive(false);

        // Is a shield (or a sword) in the path of the blow, near where it lands?
        Vector3 from = weaponPivot ? weaponPivot.position : transform.position + Vector3.up * 1.4f;
        Vector3 back = (from - strikePoint).normalized;
        int n = Physics.OverlapCapsuleNonAlloc(strikePoint - back * 0.06f, strikePoint + back * 0.5f, blockRadius,
                                               overlap, ~0, QueryTriggerInteraction.Collide);
        bool shield = false, blade = false;
        for (int i = 0; i < n; i++)
        {
            var w = Weapon.Of(overlap[i]);
            if (!w || !w.isActiveAndEnabled) continue;
            if (w.kind == Weapon.Kind.Shield) shield = true; else blade = true;
        }

        if (shield)
        {
            Sfx.Play(Sfx.Kind.Block, strikePoint);
            Fx.Burst(strikePoint, new Color(1f, 0.85f, 0.4f), 36, 4.5f, 0.025f, 0.45f);
            knock = -transform.forward * 1.2f;
            Raise("blocked", AttackLabel);
            SetState(State.Opening, openingSeconds + blockBonusSeconds);
        }
        else if (blade)
        {
            Sfx.Play(Sfx.Kind.Clank, strikePoint);
            Fx.Burst(strikePoint, new Color(1f, 0.95f, 0.7f), 24, 4f, 0.02f, 0.35f);
            knock = -transform.forward * 0.8f;
            Raise("parried", AttackLabel);
            SetState(State.Opening, openingSeconds + blockBonusSeconds * 0.5f);
        }
        else
        {
            Sfx.Play(Sfx.Kind.Hurt, player.position, 0.9f);
            Raise("hit_player", AttackLabel);
            SetState(State.Opening, openingSeconds * 0.7f);
        }
    }

    // ──────────────────────────────────────────────────────────────
    //  Taking hits
    // ──────────────────────────────────────────────────────────────

    void OnTriggerEnter(Collider other)
    {
        if (Current == State.Rising || Current == State.Dying) return;

        var w = Weapon.Of(other);
        if (!w || w.kind != Weapon.Kind.Blade || Time.time < nextHitTime) return;
        if (w.TipSpeed < minSwingSpeed) return;
        nextHitTime = Time.time + 0.3f;

        Vector3 at = hurtbox ? hurtbox.ClosestPoint(w.tip ? w.tip.position : other.transform.position) : transform.position + Vector3.up * 1.2f;

        if (Current == State.Opening)
        {
            Health--;
            flashUntil = Time.time + 0.12f;
            knock = -transform.forward * 2.2f;
            Sfx.Play(Sfx.Kind.Hit, at);
            Fx.Burst(at, new Color(1f, 0.55f, 0.25f), 30, 3.5f, 0.03f, 0.5f);
            Raise("damaged", Health.ToString());

            if (Health <= 0) Die();
            else SetState(State.Stagger, 0.45f);
        }
        else
        {
            Sfx.Play(Sfx.Kind.Clank, at, 0.7f);
            Fx.Burst(at, new Color(0.8f, 0.85f, 1f), 10, 2.5f, 0.015f, 0.25f);
            Raise("clank", Current.ToString().ToLowerInvariant());
        }
    }

    void Die()
    {
        SetState(State.Dying, 1.3f);
        if (telegraphRing) telegraphRing.gameObject.SetActive(false);
        if (hurtbox) hurtbox.enabled = false;
        Sfx.Play(Sfx.Kind.EnemyDie, transform.position + Vector3.up);
        Fx.Burst(transform.position + Vector3.up * 1.2f, new Color(1f, 0.5f, 0.2f), 70, 3f, 0.05f, 1.0f);
        Raise("defeated", "");
    }

    void Dying()
    {
        float k = Mathf.Clamp01(stateTime / stateLength);
        if (body)
        {
            body.localRotation = Quaternion.Euler(-70f * k * k, 0f, 0f);
            body.localScale = Vector3.one * Mathf.Lerp(1f, 0.02f, Mathf.Clamp01((k - 0.55f) / 0.45f));
        }
        if (Done) Destroy(gameObject);
    }

    // ──────────────────────────────────────────────────────────────
    //  Look
    // ──────────────────────────────────────────────────────────────

    void Animate()
    {
        float t = Time.time;

        if (body && Current != State.Dying)
        {
            float lean = Current == State.Strike ? 10f : Current == State.Stagger ? -12f : 0f;
            body.localPosition = bodyBaseLocal + Vector3.up * (Mathf.Sin(t * 2.3f) * 0.04f);
            body.localRotation = Quaternion.Slerp(body.localRotation, Quaternion.Euler(lean, 0f, 0f), 1f - Mathf.Exp(-10f * Time.deltaTime));
        }

        if (knock.sqrMagnitude > 1e-4f)
        {
            Vector3 p = transform.position + knock * Time.deltaTime;
            p.y = groundY;
            transform.position = p;
            knock = Vector3.MoveTowards(knock, Vector3.zero, 6f * Time.deltaTime);
        }

        Color glow;
        float pulse = 0.5f + 0.5f * Mathf.Sin(t * 14f);
        switch (Current)
        {
            case State.Telegraph: glow = Color.Lerp(idleGlow, threatGlow, Mathf.Clamp01(stateTime / stateLength) * (0.6f + 0.4f * pulse)); break;
            case State.Strike:    glow = threatGlow; break;
            case State.Opening:   glow = openingGlow * (0.75f + 0.25f * pulse); break;
            case State.Dying:     glow = idleGlow * (1f - Mathf.Clamp01(stateTime / stateLength)); break;
            default:              glow = idleGlow; break;
        }
        if (Time.time < flashUntil) glow = flashGlow;

        if (glowRenderers != null)
            foreach (var r in glowRenderers) SetGlow(r, glow);
    }

    void SetGlow(Renderer r, Color hdr)
    {
        if (!r) return;
        r.GetPropertyBlock(mpb);
        float m = Mathf.Max(hdr.r, Mathf.Max(hdr.g, hdr.b));
        Color baseColor = m > 1f ? new Color(hdr.r / m, hdr.g / m, hdr.b / m, 1f) : hdr;
        mpb.SetColor(BaseColorId, baseColor);
        mpb.SetColor(EmissionId, hdr);
        r.SetPropertyBlock(mpb);
    }

    void Raise(string ev, string detail) => OnEvent?.Invoke(this, ev, detail);

    static float BackOut(float x)
    {
        const float c1 = 1.70158f, c3 = c1 + 1f;
        float u = x - 1f;
        return 1f + c3 * u * u * u + c1 * u * u;
    }

    void OnDrawGizmosSelected()
    {
        if (Current != State.Telegraph && Current != State.Strike) return;
        Gizmos.color = Color.red;
        Gizmos.DrawWireSphere(strikePoint, blockRadius);
    }
}
