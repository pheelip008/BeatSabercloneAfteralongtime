// VirtualHandDriver.cs
//
// 1MAP two-hand driver. One real controller, two hands.
//
// THE FOUR MODES (radial wheel: up, right, down, left)
//   Follow  -- the default. The other hand keeps its distance and moves with yours.
//              Pick Follow again to hide or show the other hand.
//   Mirror  -- the other hand mirrors yours, left to right, across your body.
//              Picking Mirror puts both hands back to the default; picking it again clears the
//              stick offset.
//   Flick   -- Mirror turned upside down: the other hand is your hand turned 180 degrees about
//              your chest, wrist flipped (the Beat Saber flick). Pick it again to reset.
//   Park    -- the other hand stays where it is, fixed to your body.
//              Pick Park again to SWAP: you now move the parked virtual hand, starting from where
//              it is (no jump), and the hand you were moving stays behind. Swapping back puts the
//              real hand back on the controller, where your hand really is.
//
// AUTOMATIC RULES (there are no per-game settings)
//   - Follow: while both hands hold the same object they move as one rigid piece.
//   - A hand you are not moving that holds a fixed hold (climbing hold, ladder rung, lever)
//     stays on it.
//   - The stick moves the other hand while it is shown (never while the mode wheel is open).
//   - The grip speaks only for the hand you are moving (in Mirror and Flick, both hands). A hand
//     you stop moving keeps what it holds -- an object or a drawn bow string -- until you come
//     back to it (GripDrives; VirtualHandGrab, Bow).
//
// HOW IT WORKS
//   At start the working controller's TrackedPoseDriver is moved onto an invisible
//   "p_ControllerPose" object. This script then places BOTH hands every frame, which is what lets
//   a hand stay behind while the controller moves on. Hands are placed in rig space (the
//   controllers' parent, Camera Offset), so XRI locomotion and climbing carry them the way they
//   carry real controllers. Hiding a hand switches off renderers and colliders; nothing is ever
//   SetActive(false), so XRI never drops what a hand holds.
//
// SETUP
//   XR Origin, Head (Main Camera), Dominant Controller and Virtual Hand. The virtual hand is a
//   GameObject under Camera Offset with a hand mesh and a Near-Far Interactor, and NO
//   TrackedPoseDriver. The menu 1MAP > Build Sword & Shield Scene wires all of this.
//
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.Interactors.Visuals;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Climbing;

[DefaultExecutionOrder(-150)] // after Handedness (-200); before VirtualHandGrab (-140) and XRI (-105)
public class VirtualHandDriver : MonoBehaviour
{
    public enum Mode { Follow = 0, Mirror = 1, Flick = 2, Park = 3 }

    // ──────────────────────────────────────────────────────────────
    //  Inspector
    // ──────────────────────────────────────────────────────────────

    [Header("Rig (required)")]
    public Transform xrOrigin;

    [Tooltip("Main Camera. Defines the body: where the chest is and which way it faces.")]
    public Transform head;

    [Tooltip("The controller the player holds. Handedness sets this at start.")]
    public Transform dominantController;

    [Tooltip("The second hand. No TrackedPoseDriver on it.")]
    public Transform virtualHand;

    [Header("Modes in this scene")]
    [Tooltip("Radial layout: index 0 = up, 1 = right, 2 = down, 3 = left.")]
    public List<Mode> availableModes = new List<Mode> { Mode.Follow, Mode.Mirror, Mode.Flick, Mode.Park };

    public Mode startMode = Mode.Follow;

    [Header("Where the other hand starts")]
    [Tooltip("Metres from the chest: x = out toward the other hand's side, y = up, z = forward. " +
             "Mirrored automatically for a left-handed player.")]
    public Vector3 homePosition = new Vector3(0.22f, -0.05f, 0.32f);

    [Tooltip("Rotation at home relative to the body, in degrees, written for a LEFT virtual hand " +
             "(mirrored automatically for a right one).")]
    public Vector3 homeEuler = Vector3.zero;

    [Header("Body")]
    [Tooltip("Chest height below the eyes. Mirror and Flick turn about this point.")]
    public float chestBelowEyes = 0.35f;

    [Tooltip("How far the head may turn before the body turns with it, so glancing around does " +
             "not swing parked or mirrored hands.")]
    public float bodyTurnThreshold = 40f;

    [Tooltip("Degrees per second the body turns once it does.")]
    public float bodyTurnSpeed = 240f;

    [Header("Stick")]
    public bool joystickEnabled = true;
    public InputActionProperty joystickAction;

    [Tooltip("Metres per second at full deflection.")]
    public float joystickSpeed = 0.5f;

    [Header("Follow the real controller")]
    [Tooltip("Mode wheel, mode badge. Moved onto the real controller's pose at start, so they stay " +
             "in your hand even while a hand is parked or swapped.")]
    public List<Transform> followRealController = new List<Transform>();

    [Header("Debug")]
    public bool debugLogs = false;

    // ──────────────────────────────────────────────────────────────
    //  Public state
    // ──────────────────────────────────────────────────────────────

    public Mode CurrentMode { get; private set; }
    public int CurrentModeIndex => Mathf.Max(0, availableModes.IndexOf(CurrentMode));

    /// <summary>True after a Park swap: the controller moves the virtual hand.</summary>
    public bool ControllingOtherHand { get; private set; }

    /// <summary>Follow re-select hides the other hand.</summary>
    public bool OtherHandHidden { get; private set; }

    /// <summary>Follow: both hands hold one object and move as one piece.</summary>
    public bool PairedRigid { get; private set; }

    /// <summary>The hand you are not moving is on a fixed hold and stays there.</summary>
    public bool OtherHandOnFixedHold { get; private set; }

    public bool HasSecondHand => !OtherHandHidden;

    /// <summary>The hand the controller moves right now.</summary>
    public Transform ActiveHand => ControllingOtherHand ? virtualHand : dominantController;

    /// <summary>The hand placed by the mode.</summary>
    public Transform OtherHand => ControllingOtherHand ? dominantController : virtualHand;

    public XRBaseInputInteractor DominantInteractor { get; private set; }
    public XRBaseInputInteractor VirtualInteractor { get; private set; }
    public XRBaseInputInteractor ActiveInteractor => ControllingOtherHand ? VirtualInteractor : DominantInteractor;
    public XRBaseInputInteractor OtherInteractor => ControllingOtherHand ? DominantInteractor : VirtualInteractor;

    /// <summary>
    /// True when the grip speaks for this hand: the hand you are moving, and in Mirror and Flick the
    /// other hand too while it is shown. A hand the grip does not speak for keeps what it holds.
    /// </summary>
    public bool GripDrives(Transform hand)
    {
        if (!hand || !ready) return false;
        if (hand == ActiveHand) return true;
        return hand == OtherHand && !OtherHandHidden && (CurrentMode == Mode.Mirror || CurrentMode == Mode.Flick);
    }

    /// <summary>Where the real controller is (the hands may be elsewhere).</summary>
    public Transform ControllerPose => poseSource;

    /// <summary>Set by mode switchers while their wheel is open, so the stick selects instead of moving.</summary>
    public bool JoystickSuppressed { get; set; }

    /// <summary>Fired after a mode change. Arguments are (previous, next).</summary>
    public event Action<Mode, Mode> OnModeChanged;

    /// <summary>Fired when the current mode is picked again (hide, reset or swap).</summary>
    public event Action<Mode> OnModeReselected;

    /// <summary>Anything a badge would show changed: mode, swap, hide, rigid link.</summary>
    public event Action OnStateChanged;

    // ──────────────────────────────────────────────────────────────
    //  Private
    // ──────────────────────────────────────────────────────────────

    Transform rig;          // parent of the controllers (Camera Offset)
    Transform poseSource;   // carries the controller's TrackedPoseDriver
    bool ready;
    bool modeApplied;
    float otherSide = -1f;  // body-frame x sign of the other hand: -1 = left (right-handed player)
    float startTime;
    const float SettleSeconds = 0.75f;

    // body, rig space
    float bodyYaw;
    bool bodyTurning;
    Vector3 chest;
    Quaternion bodyRot = Quaternion.identity;

    // controller, rig space
    Vector3 ctrlPos;
    Quaternion ctrlRot = Quaternion.identity;

    // active hand = controller + takeover (rig space; zero while you move the real hand)
    Vector3 takeoverPos;
    Quaternion takeoverRot = Quaternion.identity;

    // per-mode state, body frame
    Vector3 followPos;
    Quaternion followRot = Quaternion.identity;
    Pose pairLocal;
    Vector3 mirrorOffset;
    Vector3 parkPos;
    Quaternion parkRot = Quaternion.identity;

    // fixed hold, world space
    Pose fixedWorld;

    bool stickArmed = true;

    readonly Hider otherHider = new Hider();
    SessionLogger logger;

    static readonly Quaternion Flip180 = Quaternion.AngleAxis(180f, Vector3.forward);
    static readonly Vector3 NeckFromEyes = new Vector3(0f, -0.07f, -0.09f);

    // ──────────────────────────────────────────────────────────────
    //  Lifecycle
    // ──────────────────────────────────────────────────────────────

    void Awake()
    {
        ready = xrOrigin && head && dominantController && virtualHand;
        if (!ready)
        {
            Debug.LogError("[VirtualHandDriver] Assign XR Origin, Head, Dominant Controller and " +
                           "Virtual Hand in the Inspector (1MAP > Build Sword & Shield Scene does it).", this);
            return;
        }

        if (availableModes == null || availableModes.Count == 0)
            availableModes = new List<Mode> { Mode.Follow, Mode.Mirror, Mode.Flick, Mode.Park };

        rig = dominantController.parent ? dominantController.parent : xrOrigin;
        if (virtualHand.parent != rig)
            Debug.LogWarning("[VirtualHandDriver] '" + virtualHand.name + "' is not a sibling of '" +
                             dominantController.name + "'. It still works, but climbing expects both " +
                             "hands under Camera Offset.", this);

        var handedness = FindAnyObjectByType<Handedness>();
        otherSide = handedness && handedness.workingHand == Handedness.Hand.Left ? 1f : -1f;

        SetUpPoseSource();
        if (!ready) return;

        DominantInteractor = FindGrabInteractor(dominantController);
        VirtualInteractor = FindGrabInteractor(virtualHand);
        logger = FindAnyObjectByType<SessionLogger>();

        foreach (var t in followRealController)
            if (t) t.SetParent(poseSource, false);
    }

    void Start()
    {
        if (!ready) return;

        startTime = Time.time;
        ReadController();
        UpdateBody(0f, snap: true);
        SetRigPose(virtualHand, HomePose());
        EnterMode(availableModes.Contains(startMode) ? startMode : availableModes[0]);
        Apply();
    }

    void OnEnable()
    {
        var a = joystickAction.action;
        if (a != null && !a.enabled) a.Enable();
        Application.onBeforeRender += OnBeforeRenderHands;
    }

    void OnDisable()
    {
        Application.onBeforeRender -= OnBeforeRenderHands;
        otherHider.Show();
    }

    void Update()
    {
        if (!ready || !modeApplied) return;

        ReadController();

        bool settling = Time.time - startTime < SettleSeconds;
        UpdateBody(Time.deltaTime, snap: settling);

        // Tracking often starts a few frames in, with the head at the floor. Keep the other hand
        // at home until it settles, so it does not start somewhere odd.
        if (settling && !ControllingOtherHand && CurrentMode != Mode.Mirror && CurrentMode != Mode.Flick)
            CaptureFrom(HomePose());

        UpdateHolds();
        ReadStick(Time.deltaTime);
        Apply();
    }

    // After the input system has moved the trackers for this frame, before XRI (order 100) moves
    // held objects onto their hands -- so nothing a hand holds lags a frame behind it.
    [BeforeRenderOrder(50)]
    void OnBeforeRenderHands()
    {
        if (!ready || !modeApplied) return;
        ReadController();
        RefreshChest();
        Apply();
    }

    // ──────────────────────────────────────────────────────────────
    //  Mode control -- called by ModeSwitcherBase
    // ──────────────────────────────────────────────────────────────

    /// <summary>Switch to a mode. Picking the current mode again runs its second action.</summary>
    public void SetMode(Mode next)
    {
        if (!ready) return;

        if (!availableModes.Contains(next))
        {
            if (debugLogs) Debug.LogWarning($"[VirtualHandDriver] {Label(next)} is not available here.", this);
            return;
        }

        if (modeApplied && next == CurrentMode) Reselect(next);
        else EnterMode(next);
    }

    public void SetModeIndex(int index)
    {
        if (availableModes.Count == 0) return;
        SetMode(availableModes[Mathf.Clamp(index, 0, availableModes.Count - 1)]);
    }

    void EnterMode(Mode next)
    {
        Mode previous = modeApplied ? CurrentMode : next;
        CurrentMode = next;
        modeApplied = true;

        ShowOther();
        PairedRigid = false;

        if (next == Mode.Mirror || next == Mode.Flick)
            ResetToDefault();           // both hands back to the default
        else
            CaptureFrom(Current(OtherHand));   // Follow and Park start from where the hand is

        if (debugLogs) Debug.Log($"[VirtualHandDriver] {Label(previous)} -> {Label(next)}", this);
        OnModeChanged?.Invoke(previous, next);
        OnStateChanged?.Invoke();
    }

    void Reselect(Mode mode)
    {
        switch (mode)
        {
            case Mode.Follow:
                if (OtherHandHidden) ShowOther(); else HideOther();
                break;

            case Mode.Mirror:
            case Mode.Flick:
                ResetToDefault();
                break;

            case Mode.Park:
                SwapControl();
                break;
        }

        if (debugLogs) Debug.Log($"[VirtualHandDriver] {Label(mode)} again: {StateLabel()}", this);
        if (logger) logger.LogMarker("mode_reselect", StateLabel());
        OnModeReselected?.Invoke(mode);
        OnStateChanged?.Invoke();
    }

    /// <summary>Your hand back on the controller, the other hand at its mode's default.</summary>
    void ResetToDefault()
    {
        ControllingOtherHand = false;
        takeoverPos = Vector3.zero;
        takeoverRot = Quaternion.identity;
        mirrorOffset = Vector3.zero;
    }

    /// <summary>
    /// Park again. Swapping to the virtual hand takes it over where it is. Swapping back puts the
    /// real hand back on the controller, where the player's hand really is. Either way the hand
    /// you let go of parks exactly where it is.
    /// </summary>
    void SwapControl()
    {
        Pose wasActive = Current(ActiveHand);
        Pose wasOther = Current(OtherHand);

        ControllingOtherHand = !ControllingOtherHand;

        if (ControllingOtherHand)
        {
            // The virtual hand keeps its pose: from now on it moves by what the controller moves.
            takeoverPos = wasOther.position - ctrlPos;
            takeoverRot = Quaternion.Inverse(ctrlRot) * wasOther.rotation;
        }
        else
        {
            // The real hand goes back onto the controller, with whatever it holds.
            takeoverPos = Vector3.zero;
            takeoverRot = Quaternion.identity;
        }

        OtherHandOnFixedHold = false;
        CaptureFrom(wasActive);
    }

    // ──────────────────────────────────────────────────────────────
    //  Pose maths (rig space)
    // ──────────────────────────────────────────────────────────────

    Pose ActivePose() => new Pose(ctrlPos + takeoverPos, ctrlRot * takeoverRot);

    Pose OtherPose(Pose active)
    {
        if (OtherHandOnFixedHold)
            return new Pose(rig.InverseTransformPoint(fixedWorld.position),
                            Quaternion.Inverse(rig.rotation) * fixedWorld.rotation);

        Quaternion inv = Quaternion.Inverse(bodyRot);

        switch (CurrentMode)
        {
            case Mode.Follow:
                if (PairedRigid) return Compose(active, pairLocal);
                return new Pose(active.position + bodyRot * followPos, bodyRot * followRot);

            case Mode.Mirror:
            {
                Vector3 p = inv * (active.position - chest);
                p.x = -p.x;
                Quaternion r = MirrorX(inv * active.rotation);
                return new Pose(chest + bodyRot * (p + mirrorOffset), bodyRot * r);
            }

            case Mode.Flick:
            {
                Vector3 p = inv * (active.position - chest);
                p.x = -p.x;
                p.y = -p.y;
                Quaternion r = Flip180 * (inv * active.rotation);
                return new Pose(chest + bodyRot * (p + mirrorOffset), bodyRot * r);
            }

            default: // Park
                return new Pose(chest + bodyRot * parkPos, bodyRot * parkRot);
        }
    }

    /// <summary>Store the other hand's pose in every mode's terms, so any mode continues from it.</summary>
    void CaptureFrom(Pose other)
    {
        Pose active = ActivePose();
        Quaternion inv = Quaternion.Inverse(bodyRot);

        followPos = inv * (other.position - active.position);
        followRot = inv * other.rotation;
        parkPos = inv * (other.position - chest);
        parkRot = inv * other.rotation;
    }

    Pose HomePose()
    {
        Vector3 p = new Vector3(homePosition.x * otherSide, homePosition.y, homePosition.z);
        Quaternion r = Quaternion.Euler(homeEuler);
        if (otherSide > 0f) r = MirrorX(r);
        return new Pose(chest + bodyRot * p, bodyRot * r);
    }

    void Apply()
    {
        Pose active = ActivePose();
        SetRigPose(ActiveHand, active);
        SetRigPose(OtherHand, OtherPose(active));

        // XRI's line visuals switch their own renderers back on.
        otherHider.Reassert();
    }

    // ──────────────────────────────────────────────────────────────
    //  Body, controller, stick, holds
    // ──────────────────────────────────────────────────────────────

    void ReadController()
    {
        if (poseSource.parent == rig)
        {
            ctrlPos = poseSource.localPosition;
            ctrlRot = poseSource.localRotation;
        }
        else
        {
            ctrlPos = rig.InverseTransformPoint(poseSource.position);
            ctrlRot = Quaternion.Inverse(rig.rotation) * poseSource.rotation;
        }
    }

    void UpdateBody(float dt, bool snap)
    {
        Quaternion headRot = Quaternion.Inverse(rig.rotation) * head.rotation;
        float yaw = YawOf(headRot);

        if (snap)
        {
            bodyYaw = yaw;
            bodyTurning = false;
        }
        else
        {
            if (Mathf.Abs(Mathf.DeltaAngle(bodyYaw, yaw)) > bodyTurnThreshold) bodyTurning = true;
            if (bodyTurning)
            {
                bodyYaw = Mathf.MoveTowardsAngle(bodyYaw, yaw, bodyTurnSpeed * dt);
                if (Mathf.Abs(Mathf.DeltaAngle(bodyYaw, yaw)) < 1f) bodyTurning = false;
            }
        }

        bodyRot = Quaternion.Euler(0f, bodyYaw, 0f);
        RefreshChest();
    }

    void RefreshChest()
    {
        // Turn about the neck, not the eyes, so looking around barely moves the chest.
        Vector3 eyes = rig.InverseTransformPoint(head.position);
        Quaternion headRot = Quaternion.Inverse(rig.rotation) * head.rotation;
        Vector3 neck = eyes + headRot * NeckFromEyes;
        chest = neck + Vector3.down * Mathf.Max(0f, chestBelowEyes + NeckFromEyes.y);
    }

    void ReadStick(float dt)
    {
        if (!joystickEnabled) return;
        var a = joystickAction.action;
        if (a == null || !a.enabled) return;

        Vector2 v = a.ReadValue<Vector2>();

        // While the wheel is open the stick selects. Afterwards, wait for it to come back to the
        // centre, so the flick that picked a mode does not also shove the hand.
        if (JoystickSuppressed) { stickArmed = false; return; }
        if (!stickArmed)
        {
            if (v.sqrMagnitude < 0.04f) stickArmed = true;
            return;
        }

        // A linked pair is one rigid object: the stick would pull the hands apart, so it rests.
        if (OtherHandHidden || OtherHandOnFixedHold || PairedRigid || v.sqrMagnitude < 0.02f) return;

        Vector3 d = new Vector3(v.x, v.y, 0f) * (joystickSpeed * dt);
        switch (CurrentMode)
        {
            case Mode.Follow:
                followPos += d;
                break;
            case Mode.Mirror:
            case Mode.Flick:
                mirrorOffset += d;
                break;
            case Mode.Park:
                parkPos += d;
                break;
        }
    }

    void UpdateHolds()
    {
        // A hand you are not moving that holds a fixed hold stays on it.
        bool onHold = HoldsFixedHold(OtherInteractor);
        if (onHold && !OtherHandOnFixedHold)
        {
            fixedWorld = new Pose(OtherHand.position, OtherHand.rotation);
            OtherHandOnFixedHold = true;
            OnStateChanged?.Invoke();
        }
        else if (!onHold && OtherHandOnFixedHold)
        {
            OtherHandOnFixedHold = false;
            CaptureFrom(Current(OtherHand));
            OnStateChanged?.Invoke();
        }

        // Follow: both hands on one object move as one rigid piece.
        bool rigid = CurrentMode == Mode.Follow && !OtherHandOnFixedHold && HoldSameObject();
        if (rigid && !PairedRigid)
        {
            pairLocal = Relative(ActivePose(), Current(OtherHand));
            PairedRigid = true;
            OnStateChanged?.Invoke();
        }
        else if (!rigid && PairedRigid)
        {
            PairedRigid = false;
            CaptureFrom(Current(OtherHand));
            OnStateChanged?.Invoke();
        }
    }

    bool HoldSameObject()
    {
        if (!DominantInteractor || !VirtualInteractor || !DominantInteractor.hasSelection || !VirtualInteractor.hasSelection)
            return false;

        var held = DominantInteractor.interactablesSelected;
        for (int i = 0; i < held.Count; i++)
            if (VirtualInteractor.IsSelecting(held[i])) return true;
        return false;
    }

    static bool HoldsFixedHold(XRBaseInputInteractor interactor)
    {
        if (!interactor || !interactor.hasSelection) return false;

        var held = interactor.interactablesSelected;
        for (int i = 0; i < held.Count; i++)
        {
            var h = held[i];
            if (h is ClimbInteractable) return true;
            if (!(h is XRGrabInteractable)) return true;   // anything that does not move with the hand
        }
        return false;
    }

    // ──────────────────────────────────────────────────────────────
    //  Show / hide the other hand
    // ──────────────────────────────────────────────────────────────

    void HideOther()
    {
        otherHider.Show();
        otherHider.Collect(OtherHand.gameObject);

        var inter = OtherInteractor;
        if (inter)
        {
            var held = inter.interactablesSelected;
            for (int i = 0; i < held.Count; i++)
                if (held[i] is Component c && c) otherHider.Collect(c.gameObject);
        }

        otherHider.Hide();
        OtherHandHidden = true;
    }

    void ShowOther()
    {
        otherHider.Show();
        OtherHandHidden = false;
    }

    /// <summary>
    /// Hides renderers and colliders and puts them back exactly as they were. Never
    /// SetActive(false): XRI drops anything held by a deactivated hand. UI under a Canvas is
    /// left alone.
    /// </summary>
    sealed class Hider
    {
        readonly List<Renderer> renderers = new List<Renderer>();
        readonly List<Collider> colliders = new List<Collider>();
        readonly List<Behaviour> lineVisuals = new List<Behaviour>();
        readonly List<bool> rendererWasOn = new List<bool>();
        readonly List<bool> colliderWasOn = new List<bool>();
        readonly List<bool> lineVisualWasOn = new List<bool>();
        bool hidden;

        public void Collect(GameObject root)
        {
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (renderers.Contains(r) || r.GetComponentInParent<Canvas>(true)) continue;
                renderers.Add(r);
                rendererWasOn.Add(r.enabled);
            }

            foreach (var c in root.GetComponentsInChildren<Collider>(true))
            {
                if (colliders.Contains(c)) continue;
                colliders.Add(c);
                colliderWasOn.Add(c.enabled);
            }

            // XRI's line visuals switch their line renderer back on every frame, after this
            // driver runs (render order 101 vs 50), so they are paused while the hand is hidden.
            foreach (var v in root.GetComponentsInChildren<CurveVisualController>(true)) AddLineVisual(v);
            foreach (var v in root.GetComponentsInChildren<XRInteractorLineVisual>(true)) AddLineVisual(v);
        }

        void AddLineVisual(Behaviour v)
        {
            if (lineVisuals.Contains(v)) return;
            lineVisuals.Add(v);
            lineVisualWasOn.Add(v.enabled);
        }

        public void Hide()
        {
            foreach (var v in lineVisuals) if (v) v.enabled = false;
            foreach (var r in renderers) if (r) r.enabled = false;
            foreach (var c in colliders) if (c) c.enabled = false;
            hidden = true;
        }

        public void Reassert()
        {
            if (!hidden) return;
            foreach (var r in renderers) if (r && r.enabled) r.enabled = false;
        }

        public void Show()
        {
            if (hidden)
            {
                for (int i = 0; i < colliders.Count; i++) if (colliders[i]) colliders[i].enabled = colliderWasOn[i];
                for (int i = 0; i < renderers.Count; i++) if (renderers[i]) renderers[i].enabled = rendererWasOn[i];
                for (int i = 0; i < lineVisuals.Count; i++) if (lineVisuals[i]) lineVisuals[i].enabled = lineVisualWasOn[i];
            }

            renderers.Clear(); rendererWasOn.Clear();
            colliders.Clear(); colliderWasOn.Clear();
            lineVisuals.Clear(); lineVisualWasOn.Clear();
            hidden = false;
        }
    }

    // ──────────────────────────────────────────────────────────────
    //  Setup helpers
    // ──────────────────────────────────────────────────────────────

    void SetUpPoseSource()
    {
        var tracked = dominantController.GetComponent<TrackedPoseDriver>();

        poseSource = new GameObject("p_ControllerPose").transform;
        poseSource.SetParent(rig, false);
        poseSource.SetLocalPositionAndRotation(dominantController.localPosition, dominantController.localRotation);

        if (!tracked)
        {
            Debug.LogError("[VirtualHandDriver] '" + dominantController.name + "' has no TrackedPoseDriver " +
                           "(Input System), so the hands cannot follow the controller.", this);
            ready = false;
            return;
        }

        var position = tracked.positionInput;
        var rotation = tracked.rotationInput;
        var state = tracked.trackingStateInput;
        var type = tracked.trackingType;
        var update = tracked.updateType;
        var ignore = tracked.ignoreTrackingState;

        // Off first, so it lets go of its actions before the copy binds them.
        tracked.enabled = false;

        var copy = poseSource.gameObject.AddComponent<TrackedPoseDriver>();
        copy.trackingType = type;
        copy.updateType = update;
        copy.ignoreTrackingState = ignore;
        copy.positionInput = position;
        copy.rotationInput = rotation;
        copy.trackingStateInput = state;
    }

    /// <summary>The interactor that grabs for a hand: Near-Far first, never poke or teleport.</summary>
    public static XRBaseInputInteractor FindGrabInteractor(Transform hand)
    {
        if (!hand) return null;

        var nearFar = hand.GetComponentInChildren<NearFarInteractor>(true);
        if (nearFar) return nearFar;

        var direct = hand.GetComponentInChildren<XRDirectInteractor>(true);
        if (direct) return direct;

        foreach (var i in hand.GetComponentsInChildren<XRBaseInputInteractor>(true))
        {
            if (i.name.IndexOf("Teleport", StringComparison.OrdinalIgnoreCase) >= 0) continue;
            return i;
        }
        return null;
    }

    void SetRigPose(Transform t, Pose p)
    {
        if (t.parent == rig) t.SetLocalPositionAndRotation(p.position, p.rotation);
        else t.SetPositionAndRotation(rig.TransformPoint(p.position), rig.rotation * p.rotation);
    }

    Pose Current(Transform t)
    {
        if (t.parent == rig) return new Pose(t.localPosition, t.localRotation);
        return new Pose(rig.InverseTransformPoint(t.position), Quaternion.Inverse(rig.rotation) * t.rotation);
    }

    static Pose Relative(Pose a, Pose b)
    {
        Quaternion inv = Quaternion.Inverse(a.rotation);
        return new Pose(inv * (b.position - a.position), inv * b.rotation);
    }

    static Pose Compose(Pose a, Pose rel) =>
        new Pose(a.position + a.rotation * rel.position, a.rotation * rel.rotation);

    /// <summary>Reflects a rotation across the body's left-right midplane.</summary>
    static Quaternion MirrorX(Quaternion q) => new Quaternion(q.x, -q.y, -q.z, q.w);

    static float YawOf(Quaternion q)
    {
        Vector3 f = q * Vector3.forward;
        f.y = 0f;
        if (f.sqrMagnitude < 1e-4f)
        {
            f = q * Vector3.up;   // looking straight down or up: the top of the head points forward
            f.y = 0f;
        }
        return Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
    }

    // ──────────────────────────────────────────────────────────────
    //  Labels for UI and logging
    // ──────────────────────────────────────────────────────────────

    public static string Label(Mode m)
    {
        switch (m)
        {
            case Mode.Follow: return "Follow";
            case Mode.Mirror: return "Mirror";
            case Mode.Flick:  return "Flick";
            case Mode.Park:   return "Park";
            default:          return m.ToString();
        }
    }

    /// <summary>Mode plus what the re-select did, e.g. "Park (swapped)".</summary>
    public string StateLabel()
    {
        string s = Label(CurrentMode);
        if (OtherHandHidden) s += " (hidden)";
        else if (ControllingOtherHand) s += " (swapped)";
        if (PairedRigid) s += " (linked)";
        if (OtherHandOnFixedHold) s += " (holding on)";
        return s;
    }
}
