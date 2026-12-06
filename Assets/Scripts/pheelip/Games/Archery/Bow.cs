// Bow.cs
//
// A bow carried by one hand and drawn by the other.
//
// Bring the hand you are moving to the string, squeeze grip, pull back, open the grip to shoot.
// An arrow is nocked for you. It flies from your hand through the bow's grip, so the drawing hand
// aims; turn your body, or nudge the bow hand with the stick, for the rest.
//
// SWAPPING MID-DRAW (Park again) does not drop the string. The drawing hand stays where it is,
// still holding the arrow, whatever the grip does -- so you can move the bow hand to aim. The
// arrow goes when the grip is open on the drawing hand: swap back with the grip open and it goes
// at once; swap back with the grip squeezed and it goes when you let go. The same rule holds any
// object in either hand (VirtualHandGrab).
//
// Drawing starts at the string, not on an object, so the bow claims that grip press from
// VirtualHandGrab. Anywhere else grip works as usual. The bow hand cannot draw its own bow.
//
using UnityEngine;

public class Bow : MonoBehaviour, VirtualHandGrab.IGripConsumer
{
    [Header("Parts (set by the builder)")]
    public Transform stringTop;
    public Transform stringBottom;
    public LineRenderer stringLine;
    public Arrow arrowPrefab;
    public ArcheryGame game;

    [Header("Draw")]
    [Tooltip("How close the hand must be to the string to take it, in metres.")]
    public float grabRadius = 0.2f;
    public float maxDraw = 0.6f;
    [Tooltip("Shorter draws are cancelled rather than shot.")]
    public float minDraw = 0.1f;
    [Tooltip("Arrow speed at full draw, m/s.")]
    public float fullDrawSpeed = 45f;
    [Tooltip("Turn the bow to point along the arrow while drawing.")]
    public bool alignWhileDrawing = true;

    /// <summary>An arrow is on the string.</summary>
    public bool Drawing => drawing;

    /// <summary>Metres of pull, 0 to Max Draw.</summary>
    public float DrawAmount => drawAmount;

    /// <summary>The hand holding the string, or null.</summary>
    public Transform DrawingHand => drawing ? hand : null;

    VirtualHandDriver driver;
    VirtualHandGrab grip;
    Transform hand;
    Arrow nocked;
    bool drawing;
    float drawAmount;
    float nextBuzz;
    Quaternion restLocal;
    float restBlend = 1f;

    void Awake() => restLocal = transform.localRotation;
    void OnEnable() => VirtualHandGrab.Register(this);

    void OnDisable()
    {
        VirtualHandGrab.Unregister(this);
        Cancel();
    }

    /// <summary>Where the string sits when nobody pulls it.</summary>
    Vector3 StringRest => (stringTop.position + stringBottom.position) * 0.5f;

    public bool TryBeginGrip(VirtualHandDriver d)
    {
        driver = d;
        if (!grip) grip = d.GetComponent<VirtualHandGrab>();
        if (!grip) grip = FindAnyObjectByType<VirtualHandGrab>();
        if (!isActiveAndEnabled || !arrowPrefab || !stringTop || !stringBottom) return false;

        Transform h = d.ActiveHand;
        if (!h || transform.IsChildOf(h)) return false;     // that hand is holding the bow
        if (drawing) return h == hand;                       // back on the drawing hand: the press keeps the draw
        if (game && !game.CanShoot) return false;
        if (Vector3.Distance(h.position, StringRest) > grabRadius) return false;

        hand = h;
        drawing = true;
        drawAmount = 0f;
        nocked = Instantiate(arrowPrefab);
        nocked.Hold();
        VirtualHandGrab.SetSceneHold(hand, true);
        Sfx.Play(Sfx.Kind.BowDraw, StringRest, 0.5f);
        return true;
    }

    // The grip came up. If you have swapped away from the drawing hand it keeps the string; the
    // shot then waits until you come back to it (LateUpdate).
    public void EndGrip()
    {
        if (drawing && GripOpenOnDrawingHand) Release();
    }

    /// <summary>The draw ends when the grip is open on the drawing hand.</summary>
    bool GripOpenOnDrawingHand =>
        !hand || !driver || !grip || (!grip.GripPressed && driver.GripDrives(hand));

    void Release()
    {
        drawing = false;
        restBlend = 0f;
        VirtualHandGrab.SetSceneHold(hand, false);

        if (nocked)
        {
            if (drawAmount >= minDraw)
            {
                float speed = fullDrawSpeed * Mathf.Pow(Mathf.Clamp01(drawAmount / maxDraw), 0.8f);
                nocked.Launch(nocked.transform.forward * speed, game);
                if (game) game.ArrowShot();
                Sfx.Play(Sfx.Kind.BowRelease, StringRest, 0.9f);
                if (driver && driver.DominantInteractor) driver.DominantInteractor.SendHapticImpulse(0.6f, 0.08f);
            }
            else
            {
                Destroy(nocked.gameObject);
            }
        }

        nocked = null;
        drawAmount = 0f;
    }

    void Cancel()
    {
        drawing = false;
        VirtualHandGrab.SetSceneHold(hand, false);
        if (nocked) Destroy(nocked.gameObject);
        nocked = null;
        drawAmount = 0f;
    }

    void LateUpdate()
    {
        if (!stringTop || !stringBottom) return;

        // Back on a drawing hand whose grip is open (or never squeezed again): shoot.
        if (drawing && GripOpenOnDrawingHand) Release();

        Vector3 nockPoint = StringRest;

        if (drawing && nocked)
        {
            Vector3 gripPoint = transform.position;
            Vector3 pull = hand.position - gripPoint;
            if (pull.sqrMagnitude < 1e-4f) pull = -transform.forward * 0.1f;
            Vector3 aim = -pull.normalized;                         // from the hand through the grip

            float brace = Vector3.Distance(gripPoint, StringRest);
            drawAmount = Mathf.Clamp(pull.magnitude - brace, 0f, maxDraw);
            nockPoint = gripPoint - aim * (brace + drawAmount);

            if (alignWhileDrawing)
            {
                Vector3 up = transform.parent ? transform.parent.up : Vector3.up;
                transform.rotation = Quaternion.LookRotation(aim, up);
            }

            nocked.transform.SetPositionAndRotation(nockPoint, Quaternion.LookRotation(aim, transform.up));

            // A rising buzz on the real controller as the draw gets heavier, while you are moving
            // the drawing hand.
            if (Time.time >= nextBuzz && driver && driver.DominantInteractor && driver.GripDrives(hand))
            {
                nextBuzz = Time.time + 0.06f;
                driver.DominantInteractor.SendHapticImpulse(0.04f + 0.22f * drawAmount / maxDraw, 0.05f);
            }
        }
        else if (restBlend < 1f)
        {
            restBlend = Mathf.MoveTowards(restBlend, 1f, Time.deltaTime * 4f);
            transform.localRotation = Quaternion.Slerp(transform.localRotation, restLocal, restBlend);
        }

        if (stringLine)
        {
            stringLine.positionCount = 3;
            stringLine.SetPosition(0, stringTop.position);
            stringLine.SetPosition(1, nockPoint);
            stringLine.SetPosition(2, stringBottom.position);
        }
    }
}
