// MainMenu.cs
//
// The 1MAP app menu (scene "Menu", built by 1MAP > Build Menu Scene). Holds the cards
// (MenuCard) and checks at start that each card's scene is in Build Settings; a card whose
// scene is missing says so instead of failing. On a click the view fades to black and the scene
// loads. Point with either controller and pull the trigger; with hands, poke or pinch.
//
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public class MainMenu : MonoBehaviour
{
    [Tooltip("Seconds to fade to black before the scene loads.")]
    public float fadeSeconds = 0.35f;
    [Range(0f, 1f)] public float volume = 0.5f;

    public bool Busy { get; private set; }
    public IReadOnlyList<MenuCard> Cards => cards;

    MenuCard[] cards = new MenuCard[0];
    AudioSource source;
    AudioClip hoverClip, selectClip;

    void Start()
    {
        cards = GetComponentsInChildren<MenuCard>(true);
        foreach (var card in cards)
        {
            if (string.IsNullOrEmpty(card.scenePath))
                card.SetUnavailable("No scene set");
            else if (SceneUtility.GetBuildIndexByScenePath(card.scenePath) < 0)
            {
                card.SetUnavailable("Not in Build Settings");
                Debug.LogWarning("[1MAP menu] '" + card.scenePath + "' is not in the Build Settings scene list, so its card is off.");
            }
        }

        source = gameObject.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.spatialBlend = 0f;
        hoverClip = Tone("p_MenuHover", 0.03f, (1900f, 0f));
        selectClip = Tone("p_MenuSelect", 0.26f, (660f, 0f), (990f, 0.08f));
    }

    public void PlayHover()
    {
        if (!source || !hoverClip) return;
        source.pitch = Random.Range(0.95f, 1.05f);
        source.PlayOneShot(hoverClip, volume * 0.4f);
    }

    /// <summary>Opens the card whose scene path or file name matches, e.g. "archery".</summary>
    public bool Open(string scene)
    {
        foreach (var card in cards)
            if (card.scenePath == scene || System.IO.Path.GetFileNameWithoutExtension(card.scenePath) == scene)
                return Open(card);
        return false;
    }

    public bool Open(MenuCard card)
    {
        if (Busy || !card || !card.Available) return false;
        int index = SceneUtility.GetBuildIndexByScenePath(card.scenePath);
        if (index < 0)
        {
            card.SetUnavailable("Not in Build Settings");
            return false;
        }

        Busy = true;
        foreach (var other in cards)
            if (other != card) other.Dim(true);
        card.ShowLoading();
        if (source && selectClip)
        {
            source.pitch = 1f;
            source.PlayOneShot(selectClip, volume);
        }
        StartCoroutine(FadeAndLoad(index));
        return true;
    }

    IEnumerator FadeAndLoad(int buildIndex)
    {
        var fade = MakeFade();
        for (float t = 0f; t < fadeSeconds; t += Time.unscaledDeltaTime)
        {
            if (fade) fade.alpha = t / fadeSeconds;
            yield return null;
        }
        if (fade) fade.alpha = 1f;
        yield return SceneManager.LoadSceneAsync(buildIndex, LoadSceneMode.Single);
    }

    /// <summary>A black sheet just in front of the eyes, drawn over everything else.</summary>
    static CanvasGroup MakeFade()
    {
        var cam = Camera.main;
        if (!cam) return null;

        var go = new GameObject("p_MenuFade", typeof(RectTransform), typeof(Canvas), typeof(CanvasGroup));
        go.transform.SetParent(cam.transform, false);
        go.transform.localPosition = new Vector3(0f, 0f, Mathf.Max(cam.nearClipPlane * 2f, 0.05f));
        go.transform.localRotation = Quaternion.identity;
        ((RectTransform)go.transform).sizeDelta = new Vector2(3f, 3f);

        var canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = 32000;

        var group = go.GetComponent<CanvasGroup>();
        group.alpha = 0f;
        group.blocksRaycasts = false;
        group.interactable = false;

        var sheet = new GameObject("Black", typeof(RectTransform), typeof(Image));
        sheet.transform.SetParent(go.transform, false);
        var rt = (RectTransform)sheet.transform;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
        var image = sheet.GetComponent<Image>();
        image.color = Color.black;
        image.raycastTarget = false;
        return group;
    }

    /// <summary>A short sine chime: each note starts at its own time and decays.</summary>
    static AudioClip Tone(string name, float seconds, params (float hz, float start)[] notes)
    {
        const int rate = 44100;
        int n = Mathf.CeilToInt(rate * seconds);
        var data = new float[n];
        float decay = seconds < 0.1f ? 120f : 14f;
        foreach (var (hz, start) in notes)
        {
            for (int i = Mathf.FloorToInt(start * rate); i < n; i++)
            {
                float t = i / (float)rate - start;
                float env = Mathf.Clamp01(t * 300f) * Mathf.Exp(-t * decay);
                data[i] += 0.35f * env * Mathf.Sin(2f * Mathf.PI * hz * t);
            }
        }
        var clip = AudioClip.Create(name, n, 1, rate, false);
        clip.SetData(data, 0);
        return clip;
    }
}
