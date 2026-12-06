// VirtualHandGrab.cs
//
// 1MAP grip router: one grip button shared by two hands.
//
// Grip is the only grab button, and it is a HOLD: squeeze to take something, keep squeezing to
// keep it, open the grip to let go. It speaks only for the hands you are moving:
//   Follow, Park   -- the hand you are moving.
//   Mirror, Flick  -- both hands (a hidden hand never takes part).
//
// SWAPS (Park again, or any mode change that hands control to the other hand)
//   A hand you stop moving keeps what it holds, whatever the grip does, until you come back to
//   it. When you come back with the grip squeezed it keeps holding, and lets go when you open the
//   grip; come back with the grip open and it lets go at once. A press that began on one hand
//   never grabs with the other. The bow string follows the same rule (Bow).
//
// A hand holding something it never squeezed (put there by AutoGrabOnStart) keeps it until you
// squeeze that hand; from then on it follows the grip like anything else. Objects an active
// AutoGrabOnStart locks in (Release Allowed off) are never let go.
//
// A press grabs only what the hand touches or points at at that moment, so holding grip and
// sweeping through objects picks nothing up.
//
// Scene scripts can claim a grip press before it reaches the hands -- the bow string does,
// because a draw starts at the string, not on an object. Implement VirtualHandGrab.IGripConsumer
// and Register; GripPressed and VirtualHandDriver.GripDrives tell it when its hold should end.
//
// HOW
//   Both hands' interactors are switched to State Change select and read their select input from
//   this script (Object Reference mode): no frame of delay, and nothing else listens on grip.
//
// SETUP
//   Same GameObject as VirtualHandDriver. Nothing to assign; it uses the driver's hands.
//
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Readers;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

[DefaultExecutionOrder(-140)] // after the driver places the hands, before XRI reads select (-105)
public class VirtualHandGrab : MonoBehaviour
{
    /// <summary>Something that wants a whole grip press (press and release) for itself.</summary>
    public interface IGripConsumer
    {
        /// <summary>Return true to take this press. It then never reaches the hands, and
        /// EndGrip runs when the button comes up.</summary>
        bool TryBeginGrip(VirtualHandDriver driver);
        void EndGrip();
    }

    static readonly List<IGripConsumer> consumers = new List<IGripConsumer>();
    public static void Register(IGripConsumer c) { if (c != null && !consumers.Contains(c)) consumers.Add(c); }
    public static void Unregister(IGripConsumer c) { consumers.Remove(c); }

    // Hands holding something a scene script looks after (the bow string), so they stay closed.
    static readonly List<Transform> sceneHolds = new List<Transform>();

    /// <summary>Mark a hand as holding something that is not an XRI selection (the bow string).</summary>
    public static void SetSceneHold(Transform hand, bool holding)
    {
        if (!hand) return;
        if (holding) { if (!sceneHolds.Contains(hand)) sceneHolds.Add(hand); }
        else sceneHolds.Remove(hand);
    }

    public static bool HasSceneHold(Transform hand) => hand && sceneHolds.Contains(hand);

#if UNITY_EDITOR
    /// <summary>Editor smoke tests squeeze the grip through this: -1 reads the controller, 0 open, 1 squeezed.</summary>
    public static int testGrip = -1;
#endif

    [Header("References (leave empty: taken from the driver)")]
    public VirtualHandDriver driver;
    public XRBaseInputInteractor dominantInteractor;
    public XRBaseInputInteractor virtualHandInteractor;

    [Header("Grip")]
    [Tooltip("The one grab button. Leave empty to use Default Binding.")]
    public InputActionProperty gripAction;
    public string defaultBinding = "<XRController>{DominantHand}/gripPressed";

    public bool debugLogs = false;

    /// <summary>The grip is squeezed right now.</summary>
    public bool GripPressed { get; private set; }

    /// <summary>Grip presses that reached the hands (not claimed by a scene script).</summary>
    public int Squeezes { get; private set; }

    /// <summary>Feeds an interactor's select: XRI selects on Press and lets go on Release.</summary>
    sealed class SelectReader : IXRInputButtonReader
    {
        public bool held;
        public int performedFrame = -10;
        public int completedFrame = -10;

        public void Press() { held = true; performedFrame = Time.frameCount; }
        public void Release() { held = false; completedFrame = Time.frameCount; }

        public bool ReadIsPerformed() => held;
        public bool ReadWasPerformedThisFrame() => performedFrame == Time.frameCount;
        public bool ReadWasCompletedThisFrame() => completedFrame == Time.frameCount;
        public float ReadValue() => held ? 1f : 0f;
        public bool TryReadValue(out float value) { value = ReadValue(); return held; }
    }

    sealed class Hand
    {
        public XRBaseInputInteractor interactor;
        public Transform root;   // the hand the driver moves
        public readonly SelectReader reader = new SelectReader();
        public XRInputButtonReader.InputSourceMode originalMode;
        public XRBaseInputInteractor.InputTriggerType originalTrigger;
        public string label;
        public bool squeezed;    // squeezed on this hand: what it holds follows the grip
    }

    Hand dom, vir;
    IGripConsumer activeConsumer;
    InputAction ownAction;
    bool ready, started, wasPressed;
    readonly List<IXRInteractable> targets = new List<IXRInteractable>();

    void Start()
    {
        started = true;
        Setup();
    }

    void OnEnable()
    {
        if (started) Setup();   // re-enabled after OnDisable handed the inputs back
    }

    void Setup()
    {
        if (!driver) driver = GetComponent<VirtualHandDriver>();
        if (!driver) driver = FindAnyObjectByType<VirtualHandDriver>();
        if (!driver)
        {
            Debug.LogError("[VirtualHandGrab] No VirtualHandDriver found.", this);
            return;
        }

        // The driver already knows which controller is the working one (Handedness).
        var d = driver.DominantInteractor ? driver.DominantInteractor : dominantInteractor;
        var v = driver.VirtualInteractor ? driver.VirtualInteractor : virtualHandInteractor;

        dom = Take(d, driver.dominantController, "real hand");
        vir = Take(v, driver.virtualHand, "virtual hand");
        if (dom == null && vir == null) return;

        var a = gripAction.action;
        if (ownAction == null && (a == null || a.bindings.Count == 0))
        {
            ownAction = new InputAction("p_Grip", InputActionType.Button, defaultBinding);
            a = ownAction;
            gripAction = new InputActionProperty(ownAction);
        }
        a.Enable();
        wasPressed = ReadGrip(a);   // a grip already squeezed when the scene starts is not a new press

        WarnIfCastersAreElsewhere(v);
        ready = true;
    }

    void OnDisable()
    {
        if (activeConsumer != null) { var c = activeConsumer; activeConsumer = null; c.EndGrip(); }
        Restore(dom);
        Restore(vir);
        dom = vir = null;
        ready = false;
    }

    void OnDestroy()
    {
        if (ownAction != null) { ownAction.Dispose(); ownAction = null; }
    }

    Hand Take(XRBaseInputInteractor interactor, Transform root, string label)
    {
        if (!interactor)
        {
            Debug.LogError("[VirtualHandGrab] The " + label + " has no Near-Far Interactor, so it cannot grab.", this);
            return null;
        }

        var h = new Hand
        {
            interactor = interactor,
            root = root ? root : interactor.transform,
            label = label,
            originalMode = interactor.selectInput.inputSourceMode,
            originalTrigger = interactor.selectActionTrigger,
        };

        interactor.selectActionTrigger = XRBaseInputInteractor.InputTriggerType.StateChange;
        interactor.selectInput.inputSourceMode = XRInputButtonReader.InputSourceMode.ObjectReference;
        interactor.selectInput.SetObjectReference(h.reader);
        return h;
    }

    static void Restore(Hand h)
    {
        if (h == null || !h.interactor) return;
        h.interactor.selectInput.inputSourceMode = h.originalMode;
        h.interactor.selectActionTrigger = h.originalTrigger;
    }

    void Update()
    {
        if (!ready) return;

        Tidy(dom);
        Tidy(vir);

        var a = gripAction.action;
        if (a == null) return;

        bool pressed = ReadGrip(a);
        bool pressedNow = pressed && !wasPressed;
        wasPressed = pressed;
        GripPressed = pressed;

        if (activeConsumer != null)
        {
            if (!pressed)
            {
                var c = activeConsumer;
                activeConsumer = null;
                c.EndGrip();
            }
        }
        else if (pressedNow && !Claim())
        {
            Squeeze();
        }

        FollowGrip(dom, pressed);
        FollowGrip(vir, pressed);
    }

    static bool ReadGrip(InputAction a)
    {
#if UNITY_EDITOR
        if (testGrip >= 0) return testGrip > 0;
#endif
        return a != null && a.IsPressed();
    }

    bool Claim()
    {
        for (int i = consumers.Count - 1; i >= 0; i--)
        {
            var c = consumers[i];
            if (c == null || (c is Object o && !o)) { consumers.RemoveAt(i); continue; }
            if (c.TryBeginGrip(driver)) { activeConsumer = c; return true; }
        }
        return false;
    }

    /// <summary>A new press: each hand the grip speaks for holds on to what it has, or takes what it touches.</summary>
    void Squeeze()
    {
        Squeezes++;
        Squeeze(dom);
        Squeeze(vir);
    }

    void Squeeze(Hand h)
    {
        if (h == null || !driver.GripDrives(h.root)) return;

        if (Holding(h))
        {
            h.squeezed = true;
            return;
        }
        if (!Touching(h)) return;

        h.reader.Press();
        h.squeezed = true;
        if (debugLogs) Debug.Log("[VirtualHandGrab] " + h.label + ": grab", this);
    }

    /// <summary>
    /// A squeezed hand lets go once the grip is open -- but only while the grip speaks for it. A hand
    /// you stopped moving keeps holding until you come back to it; coming back with the grip open
    /// lets go right away.
    /// </summary>
    void FollowGrip(Hand h, bool pressed)
    {
        if (h == null || !h.squeezed) return;

        if (!Holding(h))
        {
            // It lost the object some other way, or the press found nothing to take.
            if (Time.frameCount > h.reader.performedFrame + 1) h.squeezed = false;
            return;
        }
        if (pressed || !driver.GripDrives(h.root)) return;

        h.squeezed = false;
        if (Locked(h)) return;
        h.reader.Release();
        if (debugLogs) Debug.Log("[VirtualHandGrab] " + h.label + ": let go", this);
    }

    static bool Holding(Hand h) => h.interactor.hasSelection;

    /// <summary>Holds something an active AutoGrabOnStart keeps in the hand (Release Allowed off).</summary>
    static bool Locked(Hand h)
    {
        var held = h.interactor.interactablesSelected;
        for (int i = 0; i < held.Count; i++)
            if (held[i] is Component c && c && c.TryGetComponent(out AutoGrabOnStart auto) &&
                auto.isActiveAndEnabled && !auto.releaseAllowed)
                return true;
        return false;
    }

    bool Touching(Hand h)
    {
        targets.Clear();
        h.interactor.GetValidTargets(targets);
        for (int i = 0; i < targets.Count; i++)
            if (targets[i] is IXRSelectInteractable s && s.IsSelectableBy(h.interactor)) return true;
        return false;
    }

    // A press that found nothing to hold, or a hand that lost its object some other way, should
    // not read as "pressed" forever.
    static void Tidy(Hand h)
    {
        if (h == null || !h.reader.held) return;
        if (Time.frameCount > h.reader.performedFrame + 1 && !h.interactor.hasSelection) h.reader.held = false;
    }

    /// <summary>
    /// A Near-Far Interactor copied from another hand keeps that hand's casters, so it reaches for
    /// objects at the wrong place. Nothing in the Inspector shows this, so say it out loud.
    /// </summary>
    void WarnIfCastersAreElsewhere(XRBaseInputInteractor interactor)
    {
        if (!(interactor is NearFarInteractor nf)) return;

        Check(nf.farInteractionCaster as Component, "Far Interaction Caster", nf.transform);
        Check(nf.nearInteractionCaster as Component, "Near Interaction Caster", nf.transform);
        Check(nf.interactionAttachController as Component, "Interaction Attach Controller", nf.transform);
    }

    void Check(Component part, string label, Transform hand)
    {
        if (!part || part.transform.IsChildOf(hand)) return;
        Debug.LogError("[VirtualHandGrab] The virtual hand's " + label + " sits on '" + part.gameObject.name +
                       "', so it reaches for objects at that other hand. On '" + hand.name + "', set this " +
                       "field to None; the interactor builds its own on Play.", part);
    }
}
