// AutoGrabOnStart.cs
//
// Puts a grabbable object into a hand at scene start and leaves it there.
//
// WHY
//   In sword & shield we are measuring whether someone can USE a shield one-handed, not
//   whether they can pick one up. If participants start empty-handed, "failed to acquire the
//   shield" contaminates every block-rate number. Starting them armed removes that.
//
//   It also keeps real physics: the shield is a proper Rigidbody with a collider, so
//   projectiles bounce off it, which a plain parented child cannot do on its own.
//
// SETUP
//   Put this on the sword or the shield. Assign the interactable (usually on the same object)
//   and the interactor on the hand it should start in:
//     Sword  -> the Near-Far Interactor on Right Controller
//     Shield -> the Near-Far Interactor on Virtual Left Hand
//
//   Release Allowed OFF locks the object in that hand: the grip never lets go of it, and if
//   something knocks it out it goes straight back -- for study runs, where a fumbled grip must not
//   cost a trial. ON, it starts in the hand and then follows the grip like anything else: once
//   you squeeze that hand, opening the grip lets go (see VirtualHandGrab).
//
using System.Collections;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

public class AutoGrabOnStart : MonoBehaviour
{
    [Header("What to grab")]
    [Tooltip("Leave empty to use the XRGrabInteractable on this GameObject.")]
    public XRBaseInteractable interactable;

    public enum StartHand { Assigned, WorkingHand, VirtualHand }

    [Header("Which hand grabs it")]
    [Tooltip("WorkingHand / VirtualHand are looked up at start through VirtualHandDriver, so they " +
             "stay right for a left-handed participant. Assigned uses the Interactor field.")]
    public StartHand startIn = StartHand.Assigned;
    public XRBaseInteractor interactor;

    [Header("Options")]
    [Tooltip("Frames to wait before grabbing. XRI needs a frame or two to register everything.")]
    public int framesToWait = 2;

    [Tooltip("Off: locked in the hand, so a fumbled grip never costs a trial. On: it starts in the hand, then follows the grip.")]
    public bool releaseAllowed = false;

    XRInteractionManager manager;

    void Awake()
    {
        if (!interactable) interactable = GetComponent<XRBaseInteractable>();
    }

    IEnumerator Start()
    {
        for (int i = 0; i < Mathf.Max(1, framesToWait); i++)
            yield return null;

        if (startIn != StartHand.Assigned)
        {
            var driver = FindAnyObjectByType<VirtualHandDriver>();
            if (driver)
                interactor = startIn == StartHand.WorkingHand ? driver.DominantInteractor : driver.VirtualInteractor;
        }

        if (!interactable || !interactor)
        {
            Debug.LogWarning($"[AutoGrabOnStart] {name}: assign both the interactable and the " +
                             "interactor in the Inspector.", this);
            yield break;
        }

        manager = interactable.interactionManager;
        if (!manager) manager = FindAnyObjectByType<XRInteractionManager>();

        if (!manager)
        {
            Debug.LogWarning($"[AutoGrabOnStart] {name}: no XRInteractionManager in the scene.", this);
            yield break;
        }

        manager.SelectEnter((IXRSelectInteractor)interactor, (IXRSelectInteractable)interactable);

        if (!releaseAllowed && interactable is XRGrabInteractable grab)
        {
            // Keeping it selected means a slipped grip cannot end a trial early.
            grab.selectExited.AddListener(_ => StartCoroutine(Regrab()));
        }
    }

    IEnumerator Regrab()
    {
        yield return null;

        // Never force the object back into a hand whose interactor is switched off.
        if (manager && interactable && interactor && interactor.isActiveAndEnabled && !interactable.isSelected)
            manager.SelectEnter((IXRSelectInteractor)interactor, (IXRSelectInteractable)interactable);
    }
}
