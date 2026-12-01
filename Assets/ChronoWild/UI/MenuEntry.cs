using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ChronoWild.UI
{
    /// <summary>
    /// Text-style menu entry: on hover or keyboard selection an accent bar grows on the left, the
    /// label slides right and takes the accent colour, and a faint band appears behind it.
    /// </summary>
    [RequireComponent(typeof(Button))]
    public sealed class MenuEntry : MonoBehaviour, ISelectHandler, IDeselectHandler, IPointerEnterHandler, IPointerExitHandler
    {
        public Graphic band;
        public Image bar;
        public Text label, detail;
        public Color idleText = new Color32(242, 239, 227, 255);
        public Color activeText = new Color32(255, 186, 91, 255);
        public bool primary;

        float target, current;
        bool hovered, selected;
        Vector2 labelRest;

        void Awake() => Init();

        /// <summary>Call again after assigning the references from code.</summary>
        public void Init()
        {
            if (label != null)
                labelRest = label.rectTransform.anchoredPosition;
            Apply(Mathf.SmoothStep(0, 1, current));
        }

        public void OnSelect(BaseEventData _) { selected = true; Refresh(); }
        public void OnDeselect(BaseEventData _) { selected = false; Refresh(); }
        public void OnPointerEnter(PointerEventData _)
        {
            hovered = true;
            // The mouse also moves keyboard focus, so only one entry is ever lit.
            EventSystem.current?.SetSelectedGameObject(gameObject);
            Refresh();
        }
        public void OnPointerExit(PointerEventData _) { hovered = false; Refresh(); }

        void Refresh() => target = hovered || selected ? 1f : 0f;

        void Update()
        {
            if (Mathf.Approximately(current, target))
                return;
            current = Mathf.MoveTowards(current, target, Time.unscaledDeltaTime * 7f);
            Apply(Mathf.SmoothStep(0, 1, current));
        }

        void Apply(float k)
        {
            if (bar != null)
            {
                bar.rectTransform.sizeDelta = new Vector2(Mathf.Lerp(primary ? 3f : 0f, 5f, k), bar.rectTransform.sizeDelta.y);
                bar.color = new Color(activeText.r, activeText.g, activeText.b, Mathf.Lerp(primary ? .6f : 0f, 1f, k));
            }
            if (band != null)
                band.color = new Color(1f, 1f, 1f, Mathf.Lerp(0f, .12f, k));
            if (label != null)
            {
                label.rectTransform.anchoredPosition = labelRest + new Vector2(10f * k, 0);
                label.color = Color.Lerp(primary ? Color.Lerp(idleText, activeText, .55f) : idleText, activeText, k);
            }
            if (detail != null)
                detail.color = new Color(1f, 1f, 1f, Mathf.Lerp(.42f, .7f, k));
        }
    }
}
