// MenuCard.cs
//
// One card on the 1MAP menu (scene "Menu"), standing for one scene. Lights up and grows a little
// under a pointer (controller ray, hand poke or pinch, or the device simulator), gives the
// pointing controller a short buzz, and asks MainMenu to open its scene on click.
//
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.UI;

public class MenuCard : MonoBehaviour,
    IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler, IPointerClickHandler
{
    [Tooltip("The scene this card opens, as listed in Build Settings, e.g. Assets/Scenes/archery.unity.")]
    public string scenePath;

    [Header("Parts")]
    public Image background;
    public Image accent;
    public TMP_Text title;
    public TMP_Text subtitle;

    [Header("Look")]
    public Color normalColor = new Color(0.102f, 0.133f, 0.188f);
    public Color hoverColor = new Color(0.149f, 0.196f, 0.282f);
    public Color pressedColor = new Color(0.204f, 0.267f, 0.373f);
    public float hoverScale = 1.035f;

    public bool Available { get; private set; } = true;
    public string Title => title ? title.text : name;

    MainMenu menu;
    CanvasGroup group;
    bool hovered, pressed, dimmed;
    float scale = 1f;

    void Awake()
    {
        menu = GetComponentInParent<MainMenu>();
        if (background) background.color = normalColor;
    }

    /// <summary>Greys the card out and says why, e.g. when its scene is missing from Build Settings.</summary>
    public void SetUnavailable(string reason)
    {
        Available = false;
        if (subtitle) subtitle.text = reason;
        Dim(true);
    }

    public void Dim(bool on)
    {
        dimmed = on;
        if (!group) group = GetComponent<CanvasGroup>();
        if (!group) group = gameObject.AddComponent<CanvasGroup>();   // not ??: Unity's fake null defeats it
        group.alpha = on ? 0.45f : 1f;
    }

    public void ShowLoading()
    {
        if (subtitle) subtitle.text = "Loading...";
    }

    void Update()
    {
        bool live = Available && !dimmed;
        Color target = live && pressed ? pressedColor : live && hovered ? hoverColor : normalColor;
        float k = 1f - Mathf.Exp(-Time.unscaledDeltaTime * 18f);
        if (background) background.color = Color.Lerp(background.color, target, k);
        scale = Mathf.Lerp(scale, live && hovered ? hoverScale : 1f, k);
        transform.localScale = new Vector3(scale, scale, 1f);
    }

    public void OnPointerEnter(PointerEventData e)
    {
        hovered = true;
        if (!Available || dimmed || (menu && menu.Busy)) return;
        Buzz(e, 0.15f, 0.02f);
        if (menu) menu.PlayHover();
    }

    public void OnPointerExit(PointerEventData e)
    {
        hovered = false;
        pressed = false;
    }

    public void OnPointerDown(PointerEventData e) => pressed = true;

    public void OnPointerUp(PointerEventData e) => pressed = false;

    public void OnPointerClick(PointerEventData e)
    {
        if (!Available || dimmed || !menu || menu.Busy) return;
        Buzz(e, 0.5f, 0.06f);
        menu.Open(this);
    }

    static void Buzz(PointerEventData e, float amplitude, float seconds)
    {
        if (e is TrackedDeviceEventData tracked && tracked.interactor is XRBaseInputInteractor hand)
            hand.SendHapticImpulse(amplitude, seconds);
    }
}
