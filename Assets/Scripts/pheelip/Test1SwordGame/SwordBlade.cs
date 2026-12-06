// SwordBlade.cs
//
// Goes on the sword. Every frame it checks what the blade touched and tells SwordGame.
//
// WHY NOT OnTriggerEnter
//   A fast swing can carry the blade further in one physics step than a target is wide, so it passes
//   straight through and the trigger never fires. Checking the whole path the blade swept since the
//   last frame cannot miss, and the sword needs no Rigidbody or collider for it.
//
using UnityEngine;

public class SwordBlade : MonoBehaviour
{
    public SwordGame game;

    [Tooltip("How thick the blade counts as when hitting, in metres.")]
    public float bladeRadius = 0.03f;
    [Tooltip("The tip must move at least this fast (metres per second) to count, so a target that appears on a resting blade scores nothing.")]
    public float minSwingSpeed = 0.2f;

    private readonly Collider[] touching = new Collider[16];
    private Transform meshTransform;
    private Vector3 localStart;
    private Vector3 localEnd;
    private Vector3 lastStart;
    private Vector3 lastEnd;

    private void Awake()
    {
        MeshFilter filter = GetComponentInChildren<MeshFilter>();
        if (!filter || !filter.sharedMesh)
        {
            Debug.LogWarning($"[SwordBlade] No mesh on '{name}', so this sword cannot hit anything.", this);
            enabled = false;
            return;
        }

        // The blade runs along the longest side of the sword mesh.
        Bounds bounds = filter.sharedMesh.bounds;
        Vector3 size = bounds.size;
        int axis = size.x > size.y ? (size.x > size.z ? 0 : 2) : (size.y > size.z ? 1 : 2);

        localStart = bounds.center;
        localEnd = bounds.center;
        localStart[axis] = bounds.min[axis];
        localEnd[axis] = bounds.max[axis];
        meshTransform = filter.transform;
    }

    private void OnEnable()
    {
        if (!meshTransform)
            return;

        lastStart = meshTransform.TransformPoint(localStart);
        lastEnd = meshTransform.TransformPoint(localEnd);
    }

    private void Update()
    {
        Vector3 start = meshTransform.TransformPoint(localStart);
        Vector3 end = meshTransform.TransformPoint(localEnd);
        float tipTravel = Vector3.Distance(end, lastEnd);

        if (tipTravel >= minSwingSpeed * Time.deltaTime)
        {
            // One check for every 5 cm the tip moved since the last frame.
            int steps = Mathf.Clamp(Mathf.CeilToInt(tipTravel / 0.05f), 1, 16);
            for (int step = 1; step <= steps; step++)
            {
                float t = (float)step / steps;
                int count = Physics.OverlapCapsuleNonAlloc(
                    Vector3.Lerp(lastStart, start, t),
                    Vector3.Lerp(lastEnd, end, t),
                    bladeRadius, touching, ~0, QueryTriggerInteraction.Collide);

                for (int i = 0; i < count; i++)
                    game.TryHit(touching[i].transform);
            }
        }

        lastStart = start;
        lastEnd = end;
    }
}
