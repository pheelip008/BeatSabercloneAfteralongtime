// ModeWheelUI.cs
//
// Shared selection graphic for all three switchers.
//
//   Layout.Radial -- slots arranged in a circle, index 0 at the top then clockwise.
//                    Used by RadialModeSwitcher so screen layout matches stick direction.
//   Layout.List   -- slots stacked vertically, index 0 at the top.
//                    Used by p_MenuModeSwitcher and by the cycle flash.
//
// SCENE SETUP
//   1. Create a world-space Canvas as a child of the hand you want it attached to
//      (usually the dominant controller, so it travels with the player).
//      Canvas -> Render Mode: World Space. Scale it to about 0.001 on all axes,
//      set Rect Transform width/height to something like 400 x 400.
//   2. Add an empty child RectTransform named "Slots" and assign it to slotContainer.
//   3. Make a slot prefab: an Image with a TMP_Text child. Assign it to slotPrefab.
//   4. Drop this component anywhere on the canvas and assign it to the switcher wheelUI field.
//
// The wheel builds one slot per entry in driver.availableModes, so adding a mode needs no
// UI work.
//
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class ModeWheelUI : MonoBehaviour
{
    public enum Layout { Radial, List }

    [Header("Build")]
    [Tooltip("Prefab for one slot: an Image on the root, a TMP_Text somewhere in its children.")]
    public GameObject slotPrefab;

    [Tooltip("Parent RectTransform the slots are instantiated under.")]
    public RectTransform slotContainer;

    [Header("Radial layout")]
    public float radius = 130f;

    [Header("List layout")]
    public float rowHeight = 60f;

    [Header("Colours")]
    public Color idleColor       = new Color(0.15f, 0.15f, 0.18f, 0.75f);
    public Color highlightColor  = new Color(0.20f, 0.65f, 1.00f, 0.95f);
    public Color currentColor    = new Color(0.35f, 0.35f, 0.40f, 0.90f);
    public Color idleTextColor   = new Color(0.85f, 0.85f, 0.90f, 1f);
    public Color activeTextColor = Color.white;

    [Header("Root")]
    [Tooltip("Object switched on and off by Show/Hide. Defaults to this GameObject.")]
    public GameObject visualRoot;

    // ── runtime ───────────────────────────────────────────────────
    readonly List<Image>    slotImages = new List<Image>();
    readonly List<TMP_Text> slotLabels = new List<TMP_Text>();

    VirtualHandDriver boundDriver;
    Layout currentLayout = Layout.Radial;
    int    highlighted   = -1;
    int    builtForCount = -1;

    void Awake()
    {
        if (!visualRoot) visualRoot = gameObject;
        visualRoot.SetActive(false);
    }

    // ──────────────────────────────────────────────────────────────
    //  Public API used by the switchers
    // ──────────────────────────────────────────────────────────────

    public void Show(VirtualHandDriver driver, Layout layout)
    {
        if (!driver) return;

        boundDriver   = driver;
        currentLayout = layout;

        Build(driver);
        ApplyLayout();
        SetHighlight(-1);

        if (visualRoot) visualRoot.SetActive(true);
    }

    public void Hide()
    {
        highlighted = -1;
        if (visualRoot) visualRoot.SetActive(false);
    }

    public void SetHighlight(int index)
    {
        highlighted = index;
        if (!boundDriver) return;

        int current = boundDriver.CurrentModeIndex;

        for (int i = 0; i < slotImages.Count; i++)
        {
            bool isHighlighted = i == index;
            bool isCurrent     = i == current;

            if (slotImages[i])
                slotImages[i].color = isHighlighted ? highlightColor
                                    : isCurrent     ? currentColor
                                                    : idleColor;

            if (slotLabels[i])
                slotLabels[i].color = isHighlighted || isCurrent ? activeTextColor : idleTextColor;
        }
    }

    // ──────────────────────────────────────────────────────────────
    //  Build and layout
    // ──────────────────────────────────────────────────────────────

    void Build(VirtualHandDriver driver)
    {
        int count = driver.availableModes.Count;
        if (count == builtForCount) return;   // already built for this mode set

        for (int i = slotContainer.childCount - 1; i >= 0; i--)
            Destroy(slotContainer.GetChild(i).gameObject);

        slotImages.Clear();
        slotLabels.Clear();

        if (!slotPrefab || !slotContainer)
        {
            Debug.LogWarning("[ModeWheelUI] slotPrefab or slotContainer not assigned.", this);
            builtForCount = -1;
            return;
        }

        for (int i = 0; i < count; i++)
        {
            GameObject go = Instantiate(slotPrefab, slotContainer);
            go.name = "Slot_" + i;

            var img = go.GetComponent<Image>();
            var txt = go.GetComponentInChildren<TMP_Text>(true);

            if (txt) txt.text = VirtualHandDriver.Label(driver.availableModes[i]);

            slotImages.Add(img);
            slotLabels.Add(txt);
        }

        builtForCount = count;
    }

    void ApplyLayout()
    {
        int count = slotImages.Count;
        if (count == 0) return;

        for (int i = 0; i < count; i++)
        {
            var rt = slotImages[i] ? slotImages[i].rectTransform : null;
            if (!rt) continue;

            if (currentLayout == Layout.Radial)
            {
                // Index 0 straight up, then clockwise -- matches the stick sector maths
                // in RadialModeSwitcher.
                float deg = 360f / count * i;
                float rad = deg * Mathf.Deg2Rad;
                rt.anchoredPosition = new Vector2(Mathf.Sin(rad) * radius,
                                                  Mathf.Cos(rad) * radius);
            }
            else
            {
                float top = (count - 1) * 0.5f * rowHeight;
                rt.anchoredPosition = new Vector2(0f, top - i * rowHeight);
            }
        }
    }

    /// <summary>Force a rebuild, e.g. after changing availableModes at runtime.</summary>
    public void Invalidate() => builtForCount = -1;
}
