// Weapon.cs
//
// Marks a held object as a Blade (it damages enemies) or a Shield (it blocks their blows), and
// measures how fast its tip moves. XRI moves held objects kinematically, so their Rigidbody
// velocity reads zero; this measures it from the tip's position instead.
//
// SETUP
//   On the sword: Kind = Blade, Tip = a child at the end of the blade.
//   On the shield: Kind = Shield.
//
using System.Collections.Generic;
using UnityEngine;

public class Weapon : MonoBehaviour
{
    public enum Kind { Blade, Shield }

    public Kind kind = Kind.Blade;

    [Tooltip("Point whose speed counts as the swing speed. Leave empty to use this object's position.")]
    public Transform tip;

    public Vector3 TipVelocity { get; private set; }
    public float TipSpeed { get; private set; }

    static readonly List<Weapon> all = new List<Weapon>();
    public static IReadOnlyList<Weapon> All => all;

    Vector3 lastTip;
    bool hasLast;

    Vector3 TipPosition => tip ? tip.position : transform.position;

    void OnEnable()
    {
        all.Add(this);
        hasLast = false;
    }

    void OnDisable() => all.Remove(this);

    void LateUpdate()
    {
        Vector3 p = TipPosition;
        if (hasLast && Time.deltaTime > 0f)
        {
            Vector3 v = (p - lastTip) / Time.deltaTime;
            TipVelocity = Vector3.Lerp(TipVelocity, v, 0.6f);
            TipSpeed = TipVelocity.magnitude;
        }
        lastTip = p;
        hasLast = true;
    }

    /// <summary>The weapon a collider belongs to, or null.</summary>
    public static Weapon Of(Collider c) => c ? c.GetComponentInParent<Weapon>() : null;
}
