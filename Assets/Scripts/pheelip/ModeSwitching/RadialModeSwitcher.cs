// RadialModeSwitcher.cs
//
// TECHNIQUE 1 -- radial / marking-menu selection.
//
//   Hold the activation button (default: thumbstick click)
//   -> push the stick past activationRadius toward one of the sectors
//   -> release to commit. Release near centre to cancel.
//
// Requiring near-full deflection is what removes the "thumb drifts toward centre while you
// press down" problem: partial deflections simply do not select anything.
//
// The wheel UI appears only after uiDelaySeconds. Novices hold, look, and pick; experts
// click-and-flick faster than the delay and never see it. Same gesture either way.
//
// Sector 0 is straight up, then clockwise, matching driver.availableModes order.
//
using UnityEngine;
using UnityEngine.InputSystem;

public class RadialModeSwitcher : ModeSwitcherBase
{
    public override string TechniqueName => "Radial";

    [Header("Selection stick")]
    [Tooltip("Usually the same thumbstick action the driver uses for positional offset. " +
             "The driver stops accumulating offset while this wheel is open.")]
    public InputActionProperty selectionStickAction;

    [Tooltip("Stick deflection required to select a sector. 0.7 means roughly 70 percent " +
             "toward the edge. Raise it to demand a firmer push.")]
    [Range(0.3f, 0.98f)]
    public float activationRadius = 0.7f;

    [Header("Behaviour")]
    [Tooltip("Delay before the wheel graphic appears. Experts finish the gesture before this.")]
    public float uiDelaySeconds = 0.25f;

    [Tooltip("Commit when the button is released. Off means commit the instant a sector is " +
             "entered, which is faster but removes the chance to correct.")]
    public bool commitOnRelease = true;

    // ── runtime state ─────────────────────────────────────────────
    bool  open;
    int   candidateIndex = -1;
    float openedAt;
    bool  uiShown;
    int   sectorChanges;   // overshoot proxy for the pilot study

    /// <summary>Sector currently under the stick, or -1 for none / cancel.</summary>
    public int CandidateIndex => candidateIndex;

    /// <summary>How many times the highlighted sector changed during the last interaction.</summary>
    public int LastSectorChanges { get; private set; }

    protected override void OnEnable()
    {
        base.OnEnable();
        var s = selectionStickAction.action;
        if (s != null && !s.enabled) s.Enable();
    }

    protected override void OnDisable()
    {
        Close();
        base.OnDisable();
    }

    void Update()
    {
        if (!driver || ModeCount == 0) return;

        if (!open)
        {
            if (ActivationBegan()) Open();
            return;
        }

        UpdateCandidate();

        // Show the wheel only once the user has hesitated past the delay.
        if (!uiShown && Time.unscaledTime - openedAt >= uiDelaySeconds)
        {
            uiShown = true;
            if (wheelUI) wheelUI.Show(driver, ModeWheelUI.Layout.Radial);
        }

        if (uiShown && wheelUI) wheelUI.SetHighlight(candidateIndex);

        if (!commitOnRelease && candidateIndex >= 0)
        {
            Commit();
            return;
        }

        // Releasing the button ends the interaction either way.
        if (ActivationReleased() || !RawPressed())
        {
            if (candidateIndex >= 0) Commit();
            else { CancelInteraction(); Close(); }
        }
    }

    // ──────────────────────────────────────────────────────────────

    void Open()
    {
        open           = true;
        openedAt       = Time.unscaledTime;
        uiShown        = false;
        candidateIndex = -1;
        sectorChanges  = 0;

        driver.JoystickSuppressed = true;   // stick means "select", not "nudge the hand"
        BeginInteraction();
    }

    void Commit()
    {
        int target = candidateIndex;
        LastSectorChanges = sectorChanges;
        Close();
        CommitIndex(target);
    }

    void Close()
    {
        if (!open) return;
        open           = false;
        uiShown        = false;
        candidateIndex = -1;

        if (wheelUI) wheelUI.Hide();
        if (driver)  driver.JoystickSuppressed = false;
    }

    void UpdateCandidate()
    {
        Vector2 v = ReadStick();
        int next;

        if (v.magnitude < activationRadius)
        {
            next = -1;                       // inside the dead zone: nothing selected
        }
        else
        {
            int count = ModeCount;
            float sector = 360f / count;

            // 0 degrees = straight up, increasing clockwise.
            float angle = Mathf.Atan2(v.x, v.y) * Mathf.Rad2Deg;
            if (angle < 0f) angle += 360f;

            next = Mathf.RoundToInt(angle / sector) % count;
        }

        if (next != candidateIndex)
        {
            if (candidateIndex >= 0 && next >= 0) sectorChanges++;
            candidateIndex = next;
        }
    }

    Vector2 ReadStick()
    {
        var s = selectionStickAction.action;
        if (s == null || !s.enabled) return Vector2.zero;
        return s.ReadValue<Vector2>();
    }
}
