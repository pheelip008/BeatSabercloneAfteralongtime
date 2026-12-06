// HandController.cs
//
// Drives finger animation on a hand mesh from grip, trigger, and the capacitive touch sensors.
//
//   grip    -> analog squeeze, curls fingers 2-5            (base Blend layer)
//   trigger -> analog pull, curls the index                  (base Blend layer)
//   index   -> capacitive: index resting on the trigger?     (Index layer WEIGHT)
//   thumb   -> capacitive: thumb resting on A / B / stick?   (Thumb layer WEIGHT)
//
// WHY THE FINGER LAYERS ARE DRIVEN BY WEIGHT, NOT BY STATES
//   An empty state with Write Defaults off does NOT release the finger back to the base layer.
//   The layer keeps holding the last pose it wrote, at full weight. So after the finger was
//   lifted once, the index froze in the pointing pose and the trigger could never curl it again.
//   A layer at weight 0 contributes nothing at all, which is the only reliable way to hand the
//   finger back to the blend tree.
//
// PER-HAND GRAB (1MAP)
//   With one controller and two hands, the controller's fingers belong to the hand you are moving.
//   The other hand only closes while it holds something -- an object, or a bow string it kept
//   drawn when you swapped away from it -- whatever the button does.
//   Assign the DOMINANT controller's actions on every hand mesh, the virtual one included; this
//   script works out at runtime which hand it belongs to. Scenes without a VirtualHandDriver
//   behave exactly as before.
//
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

public class HandController : MonoBehaviour
{
    [Header("Analog")]
    public InputActionReference gripInput;
    public InputActionReference triggerInput;

    [Header("Capacitive touch")]
    public InputActionReference indexInput;
    public InputActionReference thumbInput;

    [Header("Finger layers")]
    [Tooltip("Must match the layer name in the Animator exactly.")]
    public string indexLayerName = "Index";
    [Tooltip("Must match the layer name in the Animator exactly.")]
    public string thumbLayerName = "Thumb";
    [Tooltip("How fast a finger lifts or settles. Around 15 to 20 looks natural.")]
    public float fingerBlendSpeed = 18f;

    [Header("Per-hand grab (1MAP)")]
    [Tooltip("Close the fingers while this hand holds something.")]
    public bool curlWhileHolding = true;

    [Tooltip("Keep the fingers closed, e.g. on a hand that carries an attached bow.")]
    public bool forceGrip = false;

    private Animator animator;
    private int indexLayer = -1;
    private int thumbLayer = -1;
    private float indexWeight;
    private float thumbWeight;
    private float holdCurl;

    private VirtualHandDriver driver;
    private Transform handRoot;            // the hand this mesh belongs to, when a driver exists
    private XRBaseInteractor holdSource;   // that hand's grab interactor

    private void Awake()
    {
        animator = GetComponent<Animator>();
        if (!animator)
        {
            Debug.LogWarning($"[HandController] No Animator on '{name}', so this hand cannot " +
                             "animate. Nothing else reports this -- the hand just sits still.", this);
            return;
        }

        indexLayer = animator.GetLayerIndex(indexLayerName);
        thumbLayer = animator.GetLayerIndex(thumbLayerName);

        if (indexLayer < 0) Debug.LogWarning($"[HandController] No Animator layer named '{indexLayerName}'.", this);
        if (thumbLayer < 0) Debug.LogWarning($"[HandController] No Animator layer named '{thumbLayerName}'.", this);
    }

    private void Start()
    {
        // After Handedness and the driver's Awake, so the working hand is already known.
        driver = FindAnyObjectByType<VirtualHandDriver>();
        if (!driver) return;

        if (driver.virtualHand && transform.IsChildOf(driver.virtualHand)) handRoot = driver.virtualHand;
        else if (driver.dominantController && transform.IsChildOf(driver.dominantController)) handRoot = driver.dominantController;

        if (handRoot) holdSource = VirtualHandDriver.FindGrabInteractor(handRoot);
    }

    private void OnEnable()
    {
        // No InputActionManager in these scenes, so nothing else enables these actions.
        // A disabled action reads 0 forever without raising an error.
        Enable(gripInput);
        Enable(triggerInput);
        Enable(indexInput);
        Enable(thumbInput);
    }

    void Update()
    {
        if (!animator) return;

        // The controller's fingers drive only the hand you are moving.
        bool moving = !driver || !handRoot || driver.ActiveHand == handRoot;

        float grip       = moving ? Read(gripInput) : 0f;
        float trigger    = moving ? Read(triggerInput) : 0f;
        float indexTouch = moving ? Read(indexInput) : 1f;   // 1 = resting, so no lifted finger
        float thumbTouch = moving ? Read(thumbInput) : 1f;

        float t = 1f - Mathf.Exp(-fingerBlendSpeed * Time.deltaTime);

        bool holding = forceGrip || (curlWhileHolding &&
                       ((holdSource && holdSource.hasSelection) || VirtualHandGrab.HasSceneHold(handRoot)));
        holdCurl = Mathf.Lerp(holdCurl, holding ? 1f : 0f, t);
        grip = Mathf.Max(grip, holdCurl);

        // Parameter names are case-sensitive and must match handsanimator.controller exactly.
        animator.SetFloat("grip", grip);
        animator.SetFloat("trigger", trigger);
        animator.SetFloat("index", indexTouch);
        animator.SetFloat("thumb", thumbTouch);

        // Finger lifted  (touch = 0) -> layer weight 1 -> "out" pose shows.
        // Finger resting (touch = 1) -> layer weight 0 -> blend tree shows, so trigger/grip work.
        indexWeight = Mathf.Lerp(indexWeight, 1f - indexTouch, t);
        thumbWeight = Mathf.Lerp(thumbWeight, 1f - thumbTouch, t);

        if (indexLayer >= 0) animator.SetLayerWeight(indexLayer, indexWeight);
        if (thumbLayer >= 0) animator.SetLayerWeight(thumbLayer, thumbWeight);
    }

    // Returns 0 for an unassigned or disabled action instead of throwing.
    static float Read(InputActionReference reference)
    {
        if (reference == null || reference.action == null || !reference.action.enabled)
            return 0f;

        return reference.action.ReadValue<float>();
    }

    static void Enable(InputActionReference reference)
    {
        if (reference != null && reference.action != null && !reference.action.enabled)
            reference.action.Enable();
    }
}
