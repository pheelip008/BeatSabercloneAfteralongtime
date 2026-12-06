// ArcheryTarget.cs
//
// A scoring target: ten rings, 10 in the gold centre down to 1 at the outer edge.
// Can sway side to side (ArcheryGame switches this on in later rounds).
//
using UnityEngine;

public class ArcheryTarget : MonoBehaviour
{
    [Tooltip("Centre of the face. Its +Z is the face normal (set by the builder).")]
    public Transform face;
    [Tooltip("Radius of the outer scoring ring, in metres.")]
    public float faceRadius = 0.6f;

    [Header("Sway")]
    public float swayAmplitude = 0f;
    public float swaySpeed = 0.3f;

    Vector3 home;
    Quaternion homeRot;
    float phase;
    float wobble;

    void Awake()
    {
        home = transform.position;
        homeRot = transform.rotation;
        phase = Random.value * 10f;
    }

    /// <summary>Points for a hit at this world position: 10 at the centre, 1 at the edge, 0 off the face.</summary>
    public int Score(Vector3 worldPoint)
    {
        Transform f = face ? face : transform;
        Vector3 d = worldPoint - f.position;
        d -= f.forward * Vector3.Dot(d, f.forward);   // onto the face plane
        float r = d.magnitude;
        if (r > faceRadius) return 0;
        return 10 - Mathf.Min(9, Mathf.FloorToInt(r / (faceRadius / 10f)));
    }

    public void Wobble() => wobble = 1f;

    void Update()
    {
        Vector3 p = home;
        if (swayAmplitude > 0f)
            p += homeRot * Vector3.right * (Mathf.Sin((Time.time + phase) * swaySpeed * 2f * Mathf.PI) * swayAmplitude);
        transform.position = p;

        wobble = Mathf.MoveTowards(wobble, 0f, Time.deltaTime * 2.5f);
        transform.rotation = homeRot * Quaternion.Euler(Mathf.Sin(Time.time * 32f) * 2.5f * wobble, 0f, 0f);
    }
}
