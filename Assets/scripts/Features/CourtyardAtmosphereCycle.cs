using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Cycles the Kyoto courtyard atmosphere across four time-of-day presets when pressing T.
/// Self-bootstraps at runtime without requiring scene or prefab edits.
/// </summary>
public sealed class CourtyardAtmosphereCycle : MonoBehaviour
{
    private const string CourtyardSceneName = "Zone1_Courtyard";
    private const float TransitionDuration = 2.0f;
    private const float ToastFadeInSeconds = 0.3f;
    private const float ToastHoldSeconds = 1.4f;
    private const float ToastFadeOutSeconds = 0.5f;

    private struct AtmospherePreset
    {
        public string Label;
        public Quaternion SunRotation;
        public Color SunColor;
        public float SunIntensity;
        public Color AmbientLight;
        public Color AmbientSky;
        public Color AmbientEquator;
        public Color AmbientGround;
        public bool FogEnabled;
        public Color FogColor;
        public float FogDensity;
        public float NormalizedTimeOfDay;
    }

    private static CourtyardAtmosphereCycle instance;

    private Light sunLight;
    private DayNightConnector dayNightConnector;
    private AtmospherePreset[] presets;
    private int currentPresetIndex = 1; // Kyoto Afternoon (scene default)

    private AtmospherePreset fromState;
    private AtmospherePreset targetState;
    private bool isTransitioning;
    private float transitionElapsed;

    private CanvasGroup toastGroup;
    private Text toastLabel;
    private float toastTimer = float.MaxValue;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        TryAttachToScene(SceneManager.GetActiveScene());
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        TryAttachToScene(scene);
    }

    private static void TryAttachToScene(Scene scene)
    {
        if (scene.name != CourtyardSceneName)
            return;

        if (instance != null)
            return;

        var go = new GameObject(nameof(CourtyardAtmosphereCycle));
        instance = go.AddComponent<CourtyardAtmosphereCycle>();
    }

    private void Awake()
    {
        if (instance != null && instance != this)
        {
            Destroy(gameObject);
            return;
        }

        instance = this;
        ResolveSceneReferences();
        BuildPresetsFromCurrentScene();
        BuildMoodToast();
    }

    private void OnDestroy()
    {
        if (instance == this)
            instance = null;
    }

    private void Update()
    {
        var keyboard = Keyboard.current;
        if (keyboard != null && keyboard.tKey.wasPressedThisFrame && !IsInputBlocked())
        {
            CycleToNextPreset();
        }

        UpdateAtmosphereTransition();
        UpdateMoodToast();
    }

    private void ResolveSceneReferences()
    {
        dayNightConnector = FindAnyObjectByType<DayNightConnector>();
        if (dayNightConnector != null && dayNightConnector.SunLight != null)
            sunLight = dayNightConnector.SunLight;

        if (sunLight == null && RenderSettings.sun != null)
            sunLight = RenderSettings.sun;

        if (sunLight == null)
        {
            var lights = FindObjectsByType<Light>(FindObjectsSortMode.None);
            foreach (var candidate in lights)
            {
                if (candidate != null && candidate.type == LightType.Directional)
                {
                    sunLight = candidate;
                    break;
                }
            }
        }

        if (sunLight == null)
        {
            Debug.LogWarning("[CourtyardAtmosphereCycle] No Directional Light found in scene; cycling ambient and fog only.");
        }
        else if (RenderSettings.sun == null)
        {
            RenderSettings.sun = sunLight;
        }
    }

    private void BuildPresetsFromCurrentScene()
    {
        AtmospherePreset kyotoAfternoon = CaptureLiveState("Kyoto Afternoon");

        presets = new[]
        {
            new AtmospherePreset
            {
                Label = "Morning Mist",
                SunRotation = Quaternion.Euler(20f, 38f, 0f),
                SunColor = new Color(1.00f, 0.93f, 0.84f),
                SunIntensity = 0.95f,
                AmbientLight = new Color(0.60f, 0.66f, 0.72f),
                AmbientSky = new Color(0.58f, 0.68f, 0.78f),
                AmbientEquator = new Color(0.62f, 0.66f, 0.70f),
                AmbientGround = new Color(0.24f, 0.28f, 0.26f),
                FogEnabled = true,
                FogColor = new Color(0.80f, 0.85f, 0.88f),
                FogDensity = 0.014f,
                NormalizedTimeOfDay = 0.26f
            },
            kyotoAfternoon,
            new AtmospherePreset
            {
                Label = "Golden Hour",
                SunRotation = Quaternion.Euler(14f, -52f, 0f),
                SunColor = new Color(1.00f, 0.66f, 0.34f),
                SunIntensity = 1.10f,
                AmbientLight = new Color(0.58f, 0.39f, 0.28f),
                AmbientSky = new Color(0.56f, 0.38f, 0.32f),
                AmbientEquator = new Color(0.64f, 0.40f, 0.24f),
                AmbientGround = new Color(0.22f, 0.15f, 0.12f),
                FogEnabled = true,
                FogColor = new Color(0.82f, 0.56f, 0.38f),
                FogDensity = 0.011f,
                NormalizedTimeOfDay = 0.72f
            },
            new AtmospherePreset
            {
                Label = "Lantern Twilight",
                SunRotation = Quaternion.Euler(8f, -75f, 0f),
                SunColor = new Color(0.42f, 0.48f, 0.78f),
                SunIntensity = 0.28f,
                AmbientLight = new Color(0.14f, 0.15f, 0.28f),
                AmbientSky = new Color(0.12f, 0.15f, 0.30f),
                AmbientEquator = new Color(0.16f, 0.15f, 0.26f),
                AmbientGround = new Color(0.06f, 0.07f, 0.11f),
                FogEnabled = true,
                FogColor = new Color(0.11f, 0.13f, 0.24f),
                FogDensity = 0.013f,
                NormalizedTimeOfDay = 0.88f
            }
        };

        currentPresetIndex = 1;
        targetState = kyotoAfternoon;
    }

    private AtmospherePreset CaptureLiveState(string label)
    {
        bool fogEnabled = RenderSettings.fog;
        return new AtmospherePreset
        {
            Label = label,
            SunRotation = sunLight != null ? sunLight.transform.rotation : Quaternion.Euler(45f, -30f, 0f),
            SunColor = sunLight != null ? sunLight.color : Color.white,
            SunIntensity = sunLight != null ? sunLight.intensity : 1f,
            AmbientLight = RenderSettings.ambientLight,
            AmbientSky = RenderSettings.ambientSkyColor,
            AmbientEquator = RenderSettings.ambientEquatorColor,
            AmbientGround = RenderSettings.ambientGroundColor,
            FogEnabled = fogEnabled,
            FogColor = RenderSettings.fogColor,
            FogDensity = fogEnabled ? RenderSettings.fogDensity : 0f,
            NormalizedTimeOfDay = dayNightConnector != null ? dayNightConnector.NormalizedTimeOfDay : 0.35f
        };
    }

    private void CycleToNextPreset()
    {
        if (presets == null || presets.Length == 0)
            return;

        currentPresetIndex = (currentPresetIndex + 1) % presets.Length;
        fromState = CaptureLiveState(string.Empty);
        targetState = presets[currentPresetIndex];
        transitionElapsed = 0f;
        isTransitioning = true;

        if (targetState.FogEnabled || fromState.FogEnabled)
            RenderSettings.fog = true;

        ShowMoodToast(targetState.Label);
    }

    private void UpdateAtmosphereTransition()
    {
        if (!isTransitioning)
            return;

        transitionElapsed += Time.deltaTime;
        float progress = Mathf.Clamp01(transitionElapsed / TransitionDuration);
        float blend = Mathf.SmoothStep(0f, 1f, progress);

        if (sunLight != null)
        {
            sunLight.transform.rotation = Quaternion.Slerp(fromState.SunRotation, targetState.SunRotation, blend);
            sunLight.color = Color.Lerp(fromState.SunColor, targetState.SunColor, blend);
            sunLight.intensity = Mathf.Lerp(fromState.SunIntensity, targetState.SunIntensity, blend);
        }

        if (RenderSettings.ambientMode == AmbientMode.Trilight)
        {
            RenderSettings.ambientSkyColor = Color.Lerp(fromState.AmbientSky, targetState.AmbientSky, blend);
            RenderSettings.ambientEquatorColor = Color.Lerp(fromState.AmbientEquator, targetState.AmbientEquator, blend);
            RenderSettings.ambientGroundColor = Color.Lerp(fromState.AmbientGround, targetState.AmbientGround, blend);
        }
        else
        {
            RenderSettings.ambientLight = Color.Lerp(fromState.AmbientLight, targetState.AmbientLight, blend);
        }

        float targetFogDensity = targetState.FogEnabled ? targetState.FogDensity : 0f;
        RenderSettings.fogColor = Color.Lerp(fromState.FogColor, targetState.FogColor, blend);
        RenderSettings.fogDensity = Mathf.Lerp(fromState.FogDensity, targetFogDensity, blend);

        if (dayNightConnector != null)
        {
            float time = Mathf.Lerp(fromState.NormalizedTimeOfDay, targetState.NormalizedTimeOfDay, blend);
            dayNightConnector.SetTimeOfDay(time);
        }

        if (progress >= 1f)
        {
            isTransitioning = false;
            RenderSettings.fog = targetState.FogEnabled;
            RenderSettings.fogDensity = targetState.FogDensity;
        }
    }

    private void BuildMoodToast()
    {
        var canvasGo = new GameObject("AtmosphereToast_Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(CanvasGroup));
        canvasGo.transform.SetParent(transform, false);

        var canvas = canvasGo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 950;

        var scaler = canvasGo.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        toastGroup = canvasGo.GetComponent<CanvasGroup>();
        toastGroup.alpha = 0f;
        toastGroup.interactable = false;
        toastGroup.blocksRaycasts = false;

        var panelGo = new GameObject("MoodToastPanel", typeof(Image));
        panelGo.transform.SetParent(canvasGo.transform, false);

        var panelImage = panelGo.GetComponent<Image>();
        panelImage.color = new Color(0.08f, 0.09f, 0.13f, 0.72f);
        panelImage.raycastTarget = false;

        var panelRect = panelImage.rectTransform;
        panelRect.anchorMin = new Vector2(0.5f, 1f);
        panelRect.anchorMax = new Vector2(0.5f, 1f);
        panelRect.pivot = new Vector2(0.5f, 1f);
        panelRect.anchoredPosition = new Vector2(0f, -32f);
        panelRect.sizeDelta = new Vector2(320f, 52f);

        var textGo = new GameObject("MoodToastText", typeof(Text), typeof(Shadow));
        textGo.transform.SetParent(panelGo.transform, false);

        toastLabel = textGo.GetComponent<Text>();
        toastLabel.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        toastLabel.fontSize = 24;
        toastLabel.alignment = TextAnchor.MiddleCenter;
        toastLabel.color = new Color(0.98f, 0.95f, 0.88f, 0.96f);
        toastLabel.raycastTarget = false;

        var textRect = toastLabel.rectTransform;
        textRect.anchorMin = Vector2.zero;
        textRect.anchorMax = Vector2.one;
        textRect.offsetMin = new Vector2(16f, 6f);
        textRect.offsetMax = new Vector2(-16f, -6f);
    }

    private void ShowMoodToast(string label)
    {
        if (toastLabel == null)
            return;

        toastLabel.text = label;
        toastTimer = 0f;
    }

    private void UpdateMoodToast()
    {
        if (toastGroup == null || toastTimer >= float.MaxValue)
            return;

        toastTimer += Time.unscaledDeltaTime;
        float totalDuration = ToastFadeInSeconds + ToastHoldSeconds + ToastFadeOutSeconds;

        if (toastTimer >= totalDuration)
        {
            toastGroup.alpha = 0f;
            toastTimer = float.MaxValue;
            return;
        }

        if (toastTimer < ToastFadeInSeconds)
        {
            toastGroup.alpha = Mathf.Clamp01(toastTimer / ToastFadeInSeconds);
        }
        else if (toastTimer < ToastFadeInSeconds + ToastHoldSeconds)
        {
            toastGroup.alpha = 1f;
        }
        else
        {
            float fadeOutElapsed = toastTimer - (ToastFadeInSeconds + ToastHoldSeconds);
            toastGroup.alpha = 1f - Mathf.Clamp01(fadeOutElapsed / ToastFadeOutSeconds);
        }
    }

    private static bool IsInputBlocked()
    {
        if (Time.timeScale <= 0.0001f)
            return true;

        var player = FindAnyObjectByType<FirstPersonController>();
        if (player != null && player.IsInputBlocked)
            return true;

        var events = EventSystem.current;
        var selected = events != null ? events.currentSelectedGameObject : null;
        if (selected != null &&
            (selected.GetComponent<InputField>() != null ||
             selected.GetComponent("TMP_InputField") != null))
            return true;

        return false;
    }
}
