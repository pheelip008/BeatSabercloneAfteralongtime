// ModeIndicatorUI.cs
//
// Always-visible badge showing which mode is active, and what picking it again did:
// "Park (swapped)", "Follow (hidden)", "Follow (linked)".
//
// This is the direct answer to UIST reviewer R1: "How do users know which mode is currently
// active?" Every switching technique needs it; without it mode errors are invisible to the
// participant.
//
// SCENE SETUP
//   Small world-space Canvas on the real controller (list it in the driver's Follow Real
//   Controller, so it stays in your hand when a hand is parked). One TMP_Text for the label,
//   optionally an Image behind it for the flash. 1MAP > Build Sword & Shield Scene makes one.
//
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class ModeIndicatorUI : MonoBehaviour
{
    [Header("Source")]
    public VirtualHandDriver driver;

    [Header("Display")]
    public TMP_Text label;
    [Tooltip("Optional background. Flashes on every change to confirm the switch landed.")]
    public Image background;

    [Header("Change flash")]
    public bool  flashOnChange = true;
    public Color flashColor    = new Color(0.20f, 0.65f, 1.00f, 0.95f);
    public float flashSeconds  = 0.35f;

    Color baseColor;
    float flashUntil = -1f;

    void Awake()
    {
        if (!driver) driver = FindAnyObjectByType<VirtualHandDriver>();
        if (background) baseColor = background.color;
    }

    void OnEnable()
    {
        if (driver) driver.OnStateChanged += HandleStateChanged;
        Refresh();
    }

    void OnDisable()
    {
        if (driver) driver.OnStateChanged -= HandleStateChanged;
    }

    void Update()
    {
        Refresh();

        if (flashUntil > 0f && Time.unscaledTime >= flashUntil)
        {
            flashUntil = -1f;
            if (background) background.color = baseColor;
        }
    }

    void HandleStateChanged()
    {
        Refresh();

        if (flashOnChange && background)
        {
            background.color = flashColor;
            flashUntil = Time.unscaledTime + flashSeconds;
        }
    }

    void Refresh()
    {
        if (!driver || !label) return;

        string text = driver.StateLabel();
        if (label.text != text) label.text = text;
    }
}
