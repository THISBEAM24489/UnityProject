using Survival.Player;
using UnityEngine;
using UnityEngine.UI;

namespace Survival.UI
{
    /// <summary>
    /// Minimal health HUD built at runtime: a thin HP bar in the bottom-left corner, a short red edge flash
    /// when hurt, a "mash SPACE" prompt with progress while grabbed, and a restart line after death.
    /// </summary>
    public class PlayerHealthHUD : MonoBehaviour
    {
        public PlayerHealth health;
        [Tooltip("Peak alpha of the red flash.")]
        [Range(0f, 1f)] public float flashStrength = 0.35f;
        public float flashTime = 0.35f;

        Image _fill, _back, _flash, _struggleFill;
        Text _label, _prompt;
        GameObject _struggle;
        float _flashT, _shown;
        static Sprite _vignette;

        void Start()
        {
            if (!health) health = FindFirstObjectByType<PlayerHealth>();
            if (!health) { enabled = false; return; }
            Build();
            health.Damaged += (_, __) => _flashT = flashTime;
            _shown = health.Current;
        }

        void Build()
        {
            var canvasGo = new GameObject("HealthHUD", typeof(Canvas), typeof(CanvasScaler));
            canvasGo.transform.SetParent(transform, false);
            var canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 50;
            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;
            var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            _flash = Img(canvasGo.transform, "Flash", new Color(0.7f, 0f, 0f, 0f));
            Stretch(_flash.rectTransform);
            _flash.sprite = Vignette();
            _flash.raycastTarget = false;

            _back = Img(canvasGo.transform, "HPBack", new Color(0f, 0f, 0f, 0.55f));
            Place(_back.rectTransform, new Vector2(0f, 0f), new Vector2(40f, 40f), new Vector2(320f, 14f));
            _fill = Img(_back.transform, "HPFill", new Color(0.85f, 0.18f, 0.15f, 0.95f));
            Stretch(_fill.rectTransform, 2f);
            _fill.type = Image.Type.Filled; _fill.fillMethod = Image.FillMethod.Horizontal;
            _fill.sprite = Sprite.Create(Texture2D.whiteTexture, new Rect(0, 0, 4, 4), Vector2.one * 0.5f);
            _label = Txt(canvasGo.transform, font, 20, TextAnchor.LowerLeft);
            Place(_label.rectTransform, new Vector2(0f, 0f), new Vector2(40f, 58f), new Vector2(320f, 26f));

            _struggle = new GameObject("Struggle", typeof(RectTransform));
            _struggle.transform.SetParent(canvasGo.transform, false);
            Place((RectTransform)_struggle.transform, new Vector2(0.5f, 0.3f), Vector2.zero, new Vector2(420f, 70f));
            _prompt = Txt(_struggle.transform, font, 30, TextAnchor.UpperCenter);
            Place(_prompt.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, 0f), new Vector2(420f, 40f));
            var sb = Img(_struggle.transform, "Back", new Color(0f, 0f, 0f, 0.55f));
            Place(sb.rectTransform, new Vector2(0.5f, 0f), new Vector2(0f, 8f), new Vector2(260f, 10f));
            _struggleFill = Img(sb.transform, "Fill", new Color(1f, 1f, 1f, 0.9f));
            Stretch(_struggleFill.rectTransform, 1f);
            _struggleFill.type = Image.Type.Filled; _struggleFill.fillMethod = Image.FillMethod.Horizontal;
            _struggleFill.sprite = _fill.sprite;
            _struggle.SetActive(false);
        }

        void Update()
        {
            if (!_fill) return;
            float dt = Time.unscaledDeltaTime;
            _shown = Mathf.MoveTowards(_shown, health.Current, health.maxHealth * 1.5f * dt);
            _fill.fillAmount = _shown / Mathf.Max(1, health.maxHealth);
            _label.text = health.IsDead ? "You died - press R to restart" : $"HP {health.Current}";

            _flashT = Mathf.Max(0f, _flashT - dt);
            var c = _flash.color;
            c.a = flashStrength * (flashTime > 0f ? _flashT / flashTime : 0f) + (health.IsDead ? 0.25f : 0f);
            _flash.color = c;

            bool grabbed = health.IsGrabbed && health.breakFreeEnabled;
            if (_struggle.activeSelf != grabbed) _struggle.SetActive(grabbed);
            if (grabbed)
            {
                _prompt.text = "Mash SPACE to break free";
                _struggleFill.fillAmount = health.BreakFreeProgress;
            }
        }

        static Image Img(Transform parent, string name, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            img.color = color;
            img.raycastTarget = false;
            return img;
        }

        static Text Txt(Transform parent, Font font, int size, TextAnchor anchor)
        {
            var go = new GameObject("Text", typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            var t = go.GetComponent<Text>();
            t.font = font; t.fontSize = size; t.alignment = anchor; t.color = new Color(1f, 1f, 1f, 0.9f);
            t.raycastTarget = false;
            var shadow = go.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.7f);
            return t;
        }

        static void Place(RectTransform r, Vector2 anchor, Vector2 pos, Vector2 size)
        {
            r.anchorMin = r.anchorMax = anchor;
            r.pivot = anchor;
            r.anchoredPosition = pos;
            r.sizeDelta = size;
        }

        static void Stretch(RectTransform r, float inset = 0f)
        {
            r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one;
            r.offsetMin = new Vector2(inset, inset); r.offsetMax = new Vector2(-inset, -inset);
        }

        // Soft red edges, clear in the middle, so the flash reads without covering the view.
        static Sprite Vignette()
        {
            if (_vignette) return _vignette;
            const int n = 128;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                float d = Mathf.Sqrt(dx * dx * 0.8f + dy * dy * 0.8f);
                tex.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.55f, 1.25f, d))));
            }
            tex.Apply();
            _vignette = Sprite.Create(tex, new Rect(0, 0, n, n), Vector2.one * 0.5f);
            return _vignette;
        }
    }
}
