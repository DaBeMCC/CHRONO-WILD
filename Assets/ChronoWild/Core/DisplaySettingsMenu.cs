using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace ChronoWild.Core
{
    internal sealed partial class DisplaySettingsMenu : MonoBehaviour
    {
        const string WidthKey = "Display.Width";
        const string HeightKey = "Display.Height";
        const string RateKey = "Display.Rate";

        static readonly Color PanelColor = new Color32(10, 10, 11, 255);
        static readonly Color ButtonColor = new Color32(34, 34, 36, 255);
        static readonly Color AccentColor = new Color32(246, 211, 23, 255);
        static readonly Color InkColor = new Color32(25, 27, 21, 255);
        static readonly Color TextColor = new Color32(246, 246, 244, 255);
        static readonly Color MutedColor = new Color32(186, 186, 184, 255);
        static readonly Color DividerColor = new Color32(61, 61, 60, 255);

        Resolution[] monitorModes;
        Vector2Int[] sizes;
        int selectedSize;
        int selectedRate;
        Font font, headingFont;
        RectTransform overlay;
        RectTransform panel;
        CanvasGroup mainButtons;
        RectTransform mainActions;
        Button openButton;
        Text sizeText;
        Text performanceLabel;
        Button rate60;
        Button rate120;
        Text rate60Text;
        Text rate120Text;
        Text activeModeText;
        Text statusText;

        static bool CanSwitchRefresh => Application.platform == RuntimePlatform.WindowsPlayer;

        void Awake()
        {
            font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            headingFont = Resources.Load<Font>("SurvivalGuide/NotoSans-CondensedBlack") ?? font;
        }

        internal void InitializeMain()
        {
            BuildMenu();
            ReadModes();
            if (PlayerPrefs.HasKey(RateKey) && !Application.isEditor)
                ApplyDisplayMode();
            else
                ApplyFramePacing(false);
            RefreshActiveMode();
        }

        void ReadModes()
        {
            monitorModes = Screen.resolutions;
            var current = new Vector2Int(Screen.width, Screen.height);
            var supported = monitorModes.Select(mode => new Vector2Int(mode.width, mode.height));
            if (monitorModes.Length == 0 || Application.isEditor || Application.platform == RuntimePlatform.WebGLPlayer)
                supported = supported.Concat(new[] { new Vector2Int(1280, 720), new Vector2Int(1920, 1080) });

            sizes = supported.Append(current).Distinct().OrderBy(size => size.x).ThenBy(size => size.y).ToArray();
            var saved = new Vector2Int(PlayerPrefs.GetInt(WidthKey, current.x), PlayerPrefs.GetInt(HeightKey, current.y));
            selectedSize = System.Array.IndexOf(sizes, saved);
            if (selectedSize < 0)
                selectedSize = System.Array.IndexOf(sizes, current);
            selectedRate = PlayerPrefs.GetInt(RateKey, 60) == 120 ? 120 : 60;
        }

        Resolution FindExclusiveMode(int rate)
        {
            if (!CanSwitchRefresh)
                return default;

            var size = sizes[selectedSize];
            foreach (var mode in monitorModes)
            {
                if (mode.width == size.x && mode.height == size.y &&
                    System.Math.Abs(mode.refreshRateRatio.value - rate) < 0.6)
                    return mode;
            }
            return default;
        }

        void ApplyDisplayMode()
        {
            var size = sizes[selectedSize];
            var mode = FindExclusiveMode(selectedRate);
            if (mode.width > 0)
            {
                Screen.SetResolution(size.x, size.y, FullScreenMode.ExclusiveFullScreen, mode.refreshRateRatio);
            }
            else
            {
                var fullscreen = Screen.fullScreenMode == FullScreenMode.ExclusiveFullScreen
                    ? FullScreenMode.FullScreenWindow : Screen.fullScreenMode;
                Screen.SetResolution(size.x, size.y, fullscreen);
            }
            ApplyFramePacing(mode.width > 0);
        }

        void ApplyFramePacing(bool useVSync)
        {
            QualitySettings.vSyncCount = useVSync ? 1 : 0;
            Application.targetFrameRate = selectedRate;
        }

        void Save()
        {
            ApplyDisplayMode();
            var size = sizes[selectedSize];
            PlayerPrefs.SetInt(WidthKey, size.x);
            PlayerPrefs.SetInt(HeightKey, size.y);
            PlayerPrefs.SetInt(RateKey, selectedRate);
            PlayerPrefs.Save();
            if (pauseShell != null)
                statusText.text = $"Aplicado · {size.x} × {size.y} · {selectedRate} {(QualitySettings.vSyncCount == 1 ? "Hz" : "FPS")}";
            else
            {
                RefreshActiveMode();
                Close();
            }
        }

        void Open()
        {
            ReadModes();
            RefreshLabels();
            mainButtons.interactable = false;
            overlay.gameObject.SetActive(true);
            FitPanel();
            EventSystem.current?.SetSelectedGameObject((selectedRate == 120 ? rate120 : rate60).gameObject);
        }

        void Update()
        {
            if (overlay != null && overlay.gameObject.activeSelf && Keyboard.current?.escapeKey.wasPressedThisFrame == true)
                Close();
            // Slow push-in on the backdrop (Ken Burns) so the main menu is never a still frame.
            if (menuBackdrop != null)
            {
                float k = Mathf.SmoothStep(0, 1, Mathf.PingPong(Time.unscaledTime / 40f, 1f));
                menuBackdrop.localScale = Vector3.one * Mathf.Lerp(1f, 1.07f, k);
                menuBackdrop.anchoredPosition = new Vector2(Mathf.Lerp(0, -18, k), Mathf.Lerp(0, 6, k));
            }
        }

        void OnRectTransformDimensionsChange()
        {
            if (overlay != null)
                FitPanel();
            if (pauseShell != null)
                FitPause();
        }

        void FitPanel()
        {
            if (panel == null || !overlay.gameObject.activeSelf)
                return;

            var available = ((RectTransform)transform).rect.size - new Vector2(32, 32);
            var scale = Mathf.Clamp01(Mathf.Min(available.x / panel.sizeDelta.x, available.y / panel.sizeDelta.y));
            panel.localScale = new Vector3(scale, scale, 1f);
        }

        void Close()
        {
            if (pauseShell != null)
            {
                SetPauseTab(0);
                return;
            }

            overlay.gameObject.SetActive(false);
            mainButtons.interactable = true;
            EventSystem.current?.SetSelectedGameObject(openButton.gameObject);
        }

        void ChangeSize(int direction)
        {
            selectedSize = (selectedSize + direction + sizes.Length) % sizes.Length;
            RefreshLabels();
        }

        void SelectRate(int rate)
        {
            selectedRate = rate;
            RefreshLabels();
        }

        Text qualityText, qualityHint;

        void ChangeQuality(int step)
        {
            int next = Mathf.Clamp((int)GraphicsQuality.Current + step, 0, 3);
            GraphicsQuality.Set((GraphicsPreset)next);
            RefreshQuality();
        }

        void RefreshQuality()
        {
            if (qualityText == null)
                return;
            qualityText.text = GraphicsQuality.Current.ToString();
            qualityHint.text = GraphicsQuality.Describe(GraphicsQuality.Current);
        }

        void RefreshLabels()
        {
            if (performanceLabel) performanceLabel.text = Diagnostics.PerformanceOverlay.ShowPerformance ? "Activado" : "Desactivado";
            var size = sizes[selectedSize];
            bool exclusive = FindExclusiveMode(selectedRate).width > 0;
            sizeText.text = $"{size.x} × {size.y}";
            rate60Text.text = $"60 {(FindExclusiveMode(60).width > 0 ? "Hz" : "FPS")}";
            rate120Text.text = $"120 {(FindExclusiveMode(120).width > 0 ? "Hz" : "FPS")}";
            SetRateStyle(rate60, rate60Text, selectedRate == 60);
            SetRateStyle(rate120, rate120Text, selectedRate == 120);
            statusText.text = exclusive
                ? "Frecuencia del monitor · pantalla completa exclusiva"
                : "Límite de FPS · los Hz dependen del monitor y del sistema";
        }

        static void SetRateStyle(Button button, Text label, bool chosen)
        {
            button.image.color = chosen ? AccentColor : ButtonColor;
            label.color = chosen ? InkColor : TextColor;
        }

        void RefreshActiveMode()
        {
            int rate = Application.targetFrameRate;
            string unit = QualitySettings.vSyncCount == 1 ? "Hz" : "FPS";
            if (activeModeText != null)
                activeModeText.text = $"{GraphicsQuality.Current} · {rate} {unit}";
        }

        RectTransform menuBackdrop;

        void BuildMenu()
        {
            var canvas = (RectTransform)transform;
            var scaler = GetComponent<CanvasScaler>();
            scaler.referenceResolution = new Vector2(960, 540);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;

            mainButtons = GetComponent<CanvasGroup>();
            if (mainButtons == null)
                mainButtons = gameObject.AddComponent<CanvasGroup>();
            var background = transform.Find("Background");
            var backdrop = CreateRect(canvas, "Isla jurásica", 0, 0, 0, 0);
            backdrop.SetSiblingIndex(background == null ? 0 : background.GetSiblingIndex() + 1);
            var art = backdrop.gameObject.AddComponent<RawImage>();
            art.texture = Resources.Load<Texture2D>("JurassicMenuBackdrop");
            art.raycastTarget = false;
            var cover = backdrop.gameObject.AddComponent<AspectRatioFitter>();
            cover.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
            cover.aspectRatio = 16f / 9f;

            menuBackdrop = backdrop;

            // Cinematic framing: dark band on the left for the menu, darker floor at the bottom.
            var shade = CreateRect(canvas, "Sombra lateral", 0, 0, 0, 0);
            shade.anchorMin = Vector2.zero;
            shade.anchorMax = Vector2.one;
            shade.offsetMin = shade.offsetMax = Vector2.zero;
            shade.SetSiblingIndex(backdrop.GetSiblingIndex() + 1);
            var shadeImage = shade.gameObject.AddComponent<RawImage>();
            shadeImage.texture = HorizontalFade(new Color(.02f, .04f, .035f, .93f), new Color(.02f, .04f, .035f, 0f), .62f);
            shadeImage.raycastTarget = false;

            var actions = mainActions = CreateRect(canvas, "Menú principal", 64, 0, 430, 470);
            AnchorLeft(actions);
            var eyebrow = CreateText(actions, "UNA HISTORIA DE SUPERVIVENCIA", 0, 208, 430, 22, 12, TextAnchor.MiddleLeft);
            eyebrow.color = AccentColor;
            eyebrow.fontStyle = FontStyle.Bold;
            AnchorLeft(eyebrow.rectTransform);
            eyebrow.rectTransform.anchoredPosition = new Vector2(2, 208);
            var title = transform.Find("Title").GetComponent<Text>();
            title.rectTransform.SetParent(actions, false);
            SetRect(title.rectTransform, 0, 136, 430, 120);
            title.text = "CHRONO\nWILD";
            title.font = headingFont;
            title.fontStyle = FontStyle.Normal;
            title.fontSize = 74;
            title.lineSpacing = .74f;
            title.color = TextColor;
            title.alignment = TextAnchor.MiddleLeft;
            title.horizontalOverflow = HorizontalWrapMode.Overflow;
            title.verticalOverflow = VerticalWrapMode.Overflow;
            var titleShadow = title.gameObject.GetComponent<Shadow>() ?? title.gameObject.AddComponent<Shadow>();
            titleShadow.effectDistance = new Vector2(2, -3);
            titleShadow.effectColor = new Color(0, 0, 0, .6f);
            CreateRule(actions, 2, 54, 64, 3, AccentColor, true);
            var tagline = CreateText(actions, "Quince días antes del impacto. Repara la máquina del tiempo y escapa del Jurásico.", 0, 36, 380, 34, 13, TextAnchor.MiddleLeft);
            AnchorLeft(tagline.rectTransform);
            tagline.rectTransform.anchoredPosition = new Vector2(2, 26);
            tagline.color = MutedColor;
            tagline.horizontalOverflow = HorizontalWrapMode.Wrap;

            var play = transform.Find("Jugar").GetComponent<Button>();
            // A saved survival game (made by sleeping) adds "Continuar" on top; "Jugar" then starts over.
            var mainMenu = GetComponent<MainMenuController>();
            bool canContinue = mainMenu != null && ChronoWild.Survival.SurvivalRun.HasSave;
            float y = -34;
            Button resume = null;
            if (canContinue)
            {
                resume = CreateButton(actions, "Continuar", 0, y, 330, 44, mainMenu.Continue);
                int? day = ChronoWild.Survival.SurvivalRun.SavedDay();
                StyleMainButton(resume, actions, y, true, day.HasValue ? $"Día {day.Value}" : null);
                y -= 50;
                play.GetComponentInChildren<Text>(true).text = "Nueva partida";
            }
            else
                play.GetComponentInChildren<Text>(true).text = "Jugar";
            StyleMainButton(play, actions, y, !canContinue, canContinue ? null : "Nueva partida");
            y -= 50;
            openButton = CreateButton(actions, "Pantalla y gráficos", 0, y, 330, 44, Open);
            activeModeText = StyleMainButton(openButton, actions, y, false, "");
            y -= 50;
            var quit = transform.Find("Salir").GetComponent<Button>();
            StyleMainButton(quit, actions, y, false, null);
            EventSystem.current?.SetSelectedGameObject((resume != null ? resume : play).gameObject);

            var footer = CreateText(canvas, "CHRONO WILD  ·  Desarrollo de Videojuegos  ·  Machaca & Canales", 0, 0, 600, 24, 11, TextAnchor.MiddleLeft);
            footer.rectTransform.anchorMin = footer.rectTransform.anchorMax = footer.rectTransform.pivot = new Vector2(0, 0);
            footer.rectTransform.anchoredPosition = new Vector2(66, 18);
            footer.color = new Color(1, 1, 1, .35f);
            var keys = CreateText(canvas, "↑ ↓  navegar     ENTER  aceptar", 0, 0, 300, 24, 11, TextAnchor.MiddleRight);
            keys.rectTransform.anchorMin = keys.rectTransform.anchorMax = keys.rectTransform.pivot = new Vector2(1, 0);
            keys.rectTransform.anchoredPosition = new Vector2(-28, 18);
            keys.color = new Color(1, 1, 1, .35f);

            overlay = CreateRect(canvas, "Ajustes de pantalla", 0, 0, 0, 0);
            overlay.anchorMin = Vector2.zero;
            overlay.anchorMax = Vector2.one;
            overlay.gameObject.AddComponent<Image>().color = new Color(0, 0, 0, .96f);
            overlay.gameObject.AddComponent<CanvasGroup>().ignoreParentGroups = true;

            BuildDisplayPanel(overlay);
            overlay.gameObject.SetActive(false);
        }

        void BuildDisplayPanel(RectTransform parent)
        {
            panel = CreateRect(parent, "Panel", 0, 0, 574, 450);
            panel.gameObject.AddComponent<Image>().color = PanelColor;

            CreateText(panel, "Pantalla y gráficos", 0, 174, 480, 52, 36, TextAnchor.MiddleLeft).fontStyle = FontStyle.Bold;
            CreateRule(panel, 0, 135, 480, 1, DividerColor);
            CreateText(panel, "Resolución", -148, 109, 184, 48, 19, TextAnchor.MiddleLeft);
            CreateText(panel, "Fluidez", -148, 56, 184, 48, 19, TextAnchor.MiddleLeft);
            CreateText(panel, "Gráficos", -148, 3, 184, 48, 19, TextAnchor.MiddleLeft);

            CreateButton(panel, "‹", -10, 109, 44, 48, () => ChangeSize(-1));
            sizeText = CreateText(panel, "", 104, 109, 180, 48, 25);
            sizeText.fontStyle = FontStyle.Bold;
            CreateButton(panel, "›", 218, 109, 44, 48, () => ChangeSize(1));

            rate60 = CreateButton(panel, "60", 37, 56, 128, 48, () => SelectRate(60));
            rate120 = CreateButton(panel, "120", 173, 56, 128, 48, () => SelectRate(120));
            rate60Text = rate60.GetComponentInChildren<Text>(true);
            rate120Text = rate120.GetComponentInChildren<Text>(true);
            rate60Text.fontStyle = rate120Text.fontStyle = FontStyle.Bold;

            // Graphics preset: applied at once so the change is visible behind the menu.
            CreateButton(panel, "‹", -10, 3, 44, 48, () => ChangeQuality(-1));
            qualityText = CreateText(panel, "", 104, 3, 180, 48, 25);
            qualityText.fontStyle = FontStyle.Bold;
            CreateButton(panel, "›", 218, 3, 44, 48, () => ChangeQuality(1));
            qualityHint = CreateText(panel, "", 0, -33, 480, 30, 14, TextAnchor.MiddleLeft);
            qualityHint.color = MutedColor;
            RefreshQuality();

            CreateText(panel, "FPS y datos técnicos", -138, -78, 204, 38, 19, TextAnchor.MiddleLeft);
            var performanceButton = CreateButton(panel, "Datos técnicos", 104, -78, 228, 38, () =>
            {
                Diagnostics.PerformanceOverlay.ShowPerformance = !Diagnostics.PerformanceOverlay.ShowPerformance;
                performanceLabel.text = Diagnostics.PerformanceOverlay.ShowPerformance ? "Activado" : "Desactivado";
            });
            performanceLabel = performanceButton.GetComponentInChildren<Text>(true);
            performanceLabel.text = Diagnostics.PerformanceOverlay.ShowPerformance ? "Activado" : "Desactivado";

            statusText = CreateText(panel, "", 0, -128, 480, 31, 15, TextAnchor.MiddleLeft);
            statusText.color = MutedColor;
            CreateRule(panel, 0, -160, 480, 1, DividerColor);
            CreateButton(panel, "Volver", -145, -196, 190, 50, Close);
            var applyButton = CreateButton(panel, "Aplicar", 145, -196, 190, 50, Save);
            applyButton.image.color = AccentColor;
            applyButton.GetComponentInChildren<Text>(true).color = InkColor;
        }

        Text StyleMainButton(Button button, RectTransform parent, float y, bool primary, string detail)
        {
            var rect = (RectTransform)button.transform;
            rect.SetParent(parent, false);
            SetRect(rect, 0, y, 330, 44);
            // Transparent hit area; the look comes from the band, the accent bar and the label.
            button.image.color = new Color(1, 1, 1, 0.001f);
            button.transition = Selectable.Transition.None;
            var band = CreateRect(rect, "Banda", 0, 0, 0, 0);
            band.anchorMin = Vector2.zero;
            band.anchorMax = Vector2.one;
            band.offsetMin = band.offsetMax = Vector2.zero;
            band.SetAsFirstSibling();
            var bandImage = band.gameObject.AddComponent<RawImage>();
            bandImage.texture = HorizontalFade(Color.white, new Color(1, 1, 1, 0), 1f);
            bandImage.raycastTarget = false;
            var bar = CreateRect(rect, "Acento", 0, 0, 4, 30);
            AnchorLeft(bar);
            var barImage = bar.gameObject.AddComponent<Image>();
            barImage.raycastTarget = false;
            var label = button.GetComponentInChildren<Text>(true);
            label.font = headingFont;
            label.fontStyle = FontStyle.Normal;
            label.fontSize = 22;
            label.alignment = TextAnchor.MiddleLeft;
            label.rectTransform.anchorMin = Vector2.zero;
            label.rectTransform.anchorMax = Vector2.one;
            label.rectTransform.offsetMin = new Vector2(18, 0);
            label.rectTransform.offsetMax = new Vector2(-10, 0);
            Text detailText = null;
            if (detail != null)
            {
                detailText = CreateText(rect, detail, 0, 0, 140, 44, 12, TextAnchor.MiddleRight);
                detailText.rectTransform.anchorMin = detailText.rectTransform.anchorMax = detailText.rectTransform.pivot = new Vector2(1, .5f);
                detailText.rectTransform.anchoredPosition = new Vector2(-12, 0);
            }
            // Fields are set before AddComponent's Awake would read them, so add it inactive-safe.
            var item = button.gameObject.GetComponent<ChronoWild.UI.MenuEntry>() ?? button.gameObject.AddComponent<ChronoWild.UI.MenuEntry>();
            item.band = bandImage;
            item.bar = barImage;
            item.label = label;
            item.detail = detailText;
            item.primary = primary;
            item.activeText = AccentColor;
            item.idleText = TextColor;
            item.Init();
            return detailText;
        }

        static Texture2D HorizontalFade(Color left, Color right, float reach)
        {
            var texture = new Texture2D(128, 1, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (int x = 0; x < 128; x++)
            {
                float t = Mathf.Clamp01(x / 127f / Mathf.Max(.01f, reach));
                texture.SetPixel(x, 0, Color.Lerp(left, right, Mathf.SmoothStep(0, 1, t)));
            }
            texture.Apply();
            return texture;
        }

        static void SetRect(RectTransform rect, float x, float y, float width, float height)
        {
            AnchorLeft(rect);
            rect.sizeDelta = new Vector2(width, height);
            rect.anchoredPosition = new Vector2(x, y);
        }

        static void AnchorLeft(RectTransform rect)
        {
            rect.anchorMin = rect.anchorMax = new Vector2(0, .5f);
            rect.pivot = new Vector2(0, .5f);
        }

        static void CreateRule(RectTransform parent, float x, float y, float width, float height,
            Color color, bool left = false)
        {
            var rect = CreateRect(parent, "Separador", x, y, width, height);
            if (left)
                AnchorLeft(rect);
            var image = rect.gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
        }

        static RectTransform CreateRect(RectTransform parent, string name, float x, float y, float width, float height)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = new Vector2(x, y);
            rect.sizeDelta = new Vector2(width, height);
            return rect;
        }

        Text CreateText(RectTransform parent, string value, float x, float y, float width, float height,
            int fontSize, TextAnchor alignment = TextAnchor.MiddleCenter)
        {
            var text = CreateRect(parent, value, x, y, width, height).gameObject.AddComponent<Text>();
            text.font = fontSize >= 24 ? headingFont : font;
            if (fontSize >= 24) text.verticalOverflow = VerticalWrapMode.Overflow;
            text.fontSize = fontSize;
            text.color = TextColor;
            text.alignment = alignment;
            text.raycastTarget = false;
            text.text = value;
            return text;
        }

        Button CreateButton(RectTransform parent, string label, float x, float y, float width, float height,
            UnityEngine.Events.UnityAction action)
        {
            var rect = CreateRect(parent, label, x, y, width, height);
            var image = rect.gameObject.AddComponent<Image>();
            image.color = ButtonColor;
            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            var colors = button.colors;
            colors.colorMultiplier = 1f;
            colors.normalColor = new Color(.85f, .85f, .85f);
            colors.selectedColor = Color.white;
            colors.highlightedColor = Color.white;
            colors.pressedColor = new Color(0.60f, 0.60f, 0.60f);
            button.colors = colors;
            CreateText(rect, label, 0, 0, width, height, 19);
            button.onClick.AddListener(action);
            return button;
        }
    }
}
