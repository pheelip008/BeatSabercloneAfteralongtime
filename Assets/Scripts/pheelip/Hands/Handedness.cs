// Handedness.cs
//
// Makes the working hand a single setting: Right or Left.
//
// WHY THIS MATTERS FOR THIS STUDY
//   Unilateral upper-limb impairment can affect either arm. A participant whose right arm is
//   affected plays with their LEFT hand, so the whole rig has to flip: the left controller
//   becomes the real hand, the virtual hand becomes a right hand, and every input has to be
//   read from the left controller instead.
//
// HOW IT WORKS
//   The Input System lets you tag a device with any usage name and then bind to that name.
//   At startup this script tags whichever controller the participant holds as
//   "DominantHand". Every 1MAP binding written as
//
//       <XRController>{DominantHand}/...
//
//   therefore follows the working hand automatically, with no rebinding and no second rig.
//   If the tag is ever wiped (a controller reconnecting, OpenXR resetting its usages), it is
//   put straight back.
//
// ALSO DONE AT START
//   - VirtualHandDriver.dominantController is pointed at the working controller
//   - the working controller is switched on, the other one off
//   - anything listed in attachToWorkingHand (mode wheel, mode badge, an attached weapon) is
//     moved onto the working controller, keeping its local position
//   - the virtual hand shows a left-hand mesh or a right-hand mesh to match
//
// Set workingHand BEFORE pressing Play. It is not meant to be changed mid-session.
//
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.XR.Interaction.Toolkit.Inputs;

[DefaultExecutionOrder(-200)] // before VirtualHandDriver.Awake, which checks its references
public class Handedness : MonoBehaviour
{
    public enum Hand { Right, Left }

    /// <summary>The usage tag every 1MAP binding reads from.</summary>
    public const string DominantUsage = "DominantHand";

    [Header("Which hand the participant plays with")]
    public Hand workingHand = Hand.Right;

    [Header("Rig")]
    public Transform rightController;
    public Transform leftController;
    public VirtualHandDriver driver;

    [Header("Things that must sit on the working hand")]
    [Tooltip("Mode wheel canvas, mode badge, an ATTACHED weapon. Moved onto the working " +
             "controller at start. Grabbed weapons do not belong here -- the player picks them up.")]
    public List<Transform> attachToWorkingHand = new List<Transform>();

    [Header("Virtual hand appearance")]
    [Tooltip("Child mesh on the virtual hand shown when the participant uses their RIGHT hand " +
             "(so the virtual hand is a LEFT hand).")]
    public GameObject virtualMeshWhenRightHanded;

    [Tooltip("Child mesh on the virtual hand shown when the participant uses their LEFT hand " +
             "(so the virtual hand is a RIGHT hand).")]
    public GameObject virtualMeshWhenLeftHanded;

    [Header("Debug")]
    public bool debugLogs = true;

    public Transform WorkingController => workingHand == Hand.Right ? rightController : leftController;
    public Transform OtherController   => workingHand == Hand.Right ? leftController  : rightController;

    /// <summary>The device currently carrying the DominantHand tag, or null if none yet.</summary>
    public InputDevice TaggedDevice { get; private set; }

    bool tagging;

    void Awake()
    {
        if (!WorkingController)
        {
            Debug.LogError($"[Handedness] Working hand is {workingHand} but that controller is not assigned.", this);
            return;
        }

        if (driver) driver.dominantController = WorkingController;

        // Move things across BEFORE switching the other controller off, or they go dark with it.
        foreach (var t in attachToWorkingHand)
            if (t) t.SetParent(WorkingController, false);

        // XRI's XRInputModalityManager owns both controller GameObjects: whenever it sees motion
        // controllers it switches BOTH on together, so the idle hand comes straight back after the
        // line below switches it off -- and again every time a device reconnects. Hand the idle
        // side over to us first, then it stays off for good.
        ReleaseIdleSideFromModalityManager();

        WorkingController.gameObject.SetActive(true);
        if (OtherController) OtherController.gameObject.SetActive(false);

        if (virtualMeshWhenRightHanded) virtualMeshWhenRightHanded.SetActive(workingHand == Hand.Right);
        if (virtualMeshWhenLeftHanded)  virtualMeshWhenLeftHanded.SetActive(workingHand == Hand.Left);

        if (debugLogs)
            Debug.Log($"[Handedness] Working hand: {workingHand}. Real hand = '{WorkingController.name}'.", this);
    }

    /// <summary>
    /// Clears the idle hand's slots on XRI's XRInputModalityManager, so it stops switching that
    /// controller (and its hand-tracking twin) back on. Only the idle side is cleared, so a
    /// left-handed participant gets the mirror of this with no other change.
    /// </summary>
    void ReleaseIdleSideFromModalityManager()
    {
        var modality = FindAnyObjectByType<XRInputModalityManager>(FindObjectsInactive.Include);
        if (!modality) return;

        if (workingHand == Hand.Right)
        {
            modality.leftController = null;
            modality.leftHand = null;
        }
        else
        {
            modality.rightController = null;
            modality.rightHand = null;
        }

        if (debugLogs)
            Debug.Log($"[Handedness] Took the {(workingHand == Hand.Right ? "left" : "right")} side " +
                      "off XRInputModalityManager, so it stays switched off.", this);
    }

    void OnEnable()
    {
        InputSystem.onDeviceChange += OnDeviceChange;
        TagDevices();
    }

    void OnDisable()
    {
        InputSystem.onDeviceChange -= OnDeviceChange;
    }

    void OnDeviceChange(InputDevice device, InputDeviceChange change)
    {
        // Controllers often appear after Awake, when the XR session starts. UsageChanged is
        // included because OpenXR can reset a device's usages and wipe our tag.
        if (change == InputDeviceChange.Added ||
            change == InputDeviceChange.Reconnected ||
            change == InputDeviceChange.UsageChanged)
            TagDevices();
    }

    void TagDevices()
    {
        if (tagging) return;   // AddDeviceUsage fires UsageChanged, which would call us again
        tagging = true;

        try
        {
            string wanted = workingHand == Hand.Right ? "RightHand" : "LeftHand";
            InputDevice found = null;

            foreach (var device in InputSystem.devices)
            {
                if (!(device is XRController)) continue;

                bool isWorking = HasUsage(device, wanted);
                bool isTagged  = HasUsage(device, DominantUsage);

                if (isWorking && !isTagged) InputSystem.AddDeviceUsage(device, DominantUsage);
                if (!isWorking && isTagged) InputSystem.RemoveDeviceUsage(device, DominantUsage);

                if (isWorking) found = device;
            }

            if (found != TaggedDevice)
            {
                TaggedDevice = found;
                if (debugLogs)
                    Debug.Log(found != null
                        ? $"[Handedness] Tagged '{found.displayName}' as {DominantUsage}."
                        : $"[Handedness] No {wanted} controller connected yet -- will tag it when it appears.", this);
            }
        }
        finally
        {
            tagging = false;
        }
    }

    static bool HasUsage(InputDevice device, string usage)
    {
        foreach (var u in device.usages)
            if (string.Equals(u.ToString(), usage, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }
}
