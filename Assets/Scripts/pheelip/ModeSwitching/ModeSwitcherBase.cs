// ModeSwitcherBase.cs
//
// Shared base for the three mode-switching techniques being compared in the pilot study:
//   RadialModeSwitcher  -- hold a button, push the stick to an edge, release to commit
//   p_CycleModeSwitcher   -- one button steps to the next mode, wrapping round
//   p_MenuModeSwitcher    -- press to open a menu, stick steps the highlight, press to commit
//
// REBINDING
//   The activation input is an InputActionProperty, so you change the binding in the Inspector.
//   Set activation to LongPress to require the button to be held for longPressSeconds first.
//   That covers "stick click / A / B / trigger / long-press grip" without any code changes.
//
// TELEMETRY
//   Every switcher reports OnSwitchStarted / OnSwitchCommitted / OnSwitchCancelled so the
//   pilot study can measure switch time, error rate and overshoot without touching this code.
//
using System;
using UnityEngine;
using UnityEngine.InputSystem;

public abstract class ModeSwitcherBase : MonoBehaviour
{
    public enum Activation
    {
        Press,     // acts on the button going down
        LongPress  // acts only after the button has been held for longPressSeconds
    }

    [Header("Target")]
    public VirtualHandDriver driver;

    [Header("Activation binding (rebind here to test A / B / trigger / stick click)")]
    public InputActionProperty activationAction;
    public Activation activation = Activation.Press;
    [Tooltip("Hold duration required when activation is LongPress.")]
    public float longPressSeconds = 0.4f;

    [Header("Optional UI")]
    public ModeWheelUI wheelUI;

    [Header("Debug")]
    public bool debugLogs = false;

    // ──────────────────────────────────────────────────────────────
    //  Telemetry hooks
    // ──────────────────────────────────────────────────────────────

    /// <summary>Raised when the user begins a switch interaction.</summary>
    public event Action OnSwitchStarted;

    /// <summary>Raised on commit. Arguments: (fromIndex, toIndex, secondsSinceStart).</summary>
    public event Action<int, int, float> OnSwitchCommitted;

    /// <summary>Raised when the interaction ends without changing mode.</summary>
    public event Action<float> OnSwitchCancelled;

    /// <summary>Human-readable technique name, used by the logger.</summary>
    public abstract string TechniqueName { get; }

    // ──────────────────────────────────────────────────────────────
    //  Internal
    // ──────────────────────────────────────────────────────────────

    protected float interactionStartTime = -1f;
    float pressStartTime = -1f;
    bool  longPressArmed;

    protected virtual void OnEnable()
    {
        var a = activationAction.action;
        if (a != null && !a.enabled) a.Enable();
    }

    protected virtual void OnDisable()
    {
        if (wheelUI) wheelUI.Hide();
        if (driver) driver.JoystickSuppressed = false;
    }

    protected virtual void Awake()
    {
        if (!driver) driver = FindAnyObjectByType<VirtualHandDriver>();
        if (!driver)
            Debug.LogError($"[{GetType().Name}] No VirtualHandDriver assigned or found.", this);
    }

    // ──────────────────────────────────────────────────────────────
    //  Activation helpers -- shared by all three techniques
    // ──────────────────────────────────────────────────────────────

    /// <summary>Raw button state this frame.</summary>
    protected bool RawPressed()
    {
        var a = activationAction.action;
        return a != null && a.enabled && a.IsPressed();
    }

    /// <summary>
    /// True on the single frame the activation becomes satisfied.
    /// For Press that is the press itself; for LongPress it is when the hold time is reached.
    /// </summary>
    protected bool ActivationBegan()
    {
        var a = activationAction.action;
        if (a == null || !a.enabled) return false;

        if (activation == Activation.Press)
            return a.WasPressedThisFrame();

        // LongPress
        if (a.WasPressedThisFrame())
        {
            pressStartTime = Time.unscaledTime;
            longPressArmed = true;
        }

        if (longPressArmed && a.IsPressed() &&
            Time.unscaledTime - pressStartTime >= longPressSeconds)
        {
            longPressArmed = false;   // fire once per press
            return true;
        }

        if (a.WasReleasedThisFrame()) longPressArmed = false;
        return false;
    }

    /// <summary>True on the frame the activation button is released.</summary>
    protected bool ActivationReleased()
    {
        var a = activationAction.action;
        return a != null && a.enabled && a.WasReleasedThisFrame();
    }

    // ──────────────────────────────────────────────────────────────
    //  Commit path -- every technique funnels through here
    // ──────────────────────────────────────────────────────────────

    protected void BeginInteraction()
    {
        interactionStartTime = Time.unscaledTime;
        OnSwitchStarted?.Invoke();
        if (debugLogs) Debug.Log($"[{TechniqueName}] switch started");
    }

    protected void CommitIndex(int targetIndex)
    {
        if (!driver) return;

        int from = driver.CurrentModeIndex;
        driver.SetModeIndex(targetIndex);
        int to = driver.CurrentModeIndex;

        float elapsed = interactionStartTime >= 0f
            ? Time.unscaledTime - interactionStartTime
            : 0f;

        interactionStartTime = -1f;
        OnSwitchCommitted?.Invoke(from, to, elapsed);

        if (debugLogs)
            Debug.Log($"[{TechniqueName}] committed {VirtualHandDriver.Label(driver.availableModes[from])}" +
                      $" -> {VirtualHandDriver.Label(driver.availableModes[to])} in {elapsed:F3}s");
    }

    protected void CancelInteraction()
    {
        float elapsed = interactionStartTime >= 0f
            ? Time.unscaledTime - interactionStartTime
            : 0f;

        interactionStartTime = -1f;
        OnSwitchCancelled?.Invoke(elapsed);

        if (debugLogs) Debug.Log($"[{TechniqueName}] cancelled after {elapsed:F3}s");
    }

    protected int ModeCount => driver && driver.availableModes != null
        ? driver.availableModes.Count
        : 0;
}
