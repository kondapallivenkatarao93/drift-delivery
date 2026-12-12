using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DriftDelivery
{
    /// <summary>
    /// Reusable interactive uGUI button polish component.
    /// Provides smooth unscaled hover scaling, tactile press animation, explicit selected-state highlight,
    /// and automatic UI hover/click audio feedback via GameAudioManager.
    /// </summary>
    [RequireComponent(typeof(Selectable))]
    [DisallowMultipleComponent]
    public class ArcadeButtonFeedback : MonoBehaviour,
        IPointerEnterHandler, IPointerExitHandler,
        IPointerDownHandler, IPointerUpHandler,
        ISelectHandler, IDeselectHandler
    {
        [SerializeField] private float hoverScale = 1.038f;
        [SerializeField] private float pressedScale = 0.955f;
        [SerializeField] private float transitionSpeed = 16f;
        [SerializeField] private bool playBackSoundInsteadOfClick;
        [SerializeField] private Graphic optionalHighlightBorder;
        [SerializeField] private Color normalBorderColor = new Color(0.16f, 0.92f, 1.00f, 0.0f);
        [SerializeField] private Color activeBorderColor = new Color(0.16f, 0.92f, 1.00f, 0.95f);

        private Selectable _selectable;
        private Button _button;
        private Vector3 _baseScale = Vector3.one;
        private bool _baseScaleCaptured;
        private bool _isHovered;
        private bool _isPressed;
        private bool _isUiSelected;
        private bool _isToggledActive;

        public bool IsToggledActive => _isToggledActive;

        private void Awake()
        {
            _selectable = GetComponent<Selectable>();
            _button = GetComponent<Button>();
            CaptureBaseScaleIfNeeded();

            if (_button != null)
                _button.onClick.AddListener(HandleClicked);

            RefreshBorderImmediate();
        }

        private void OnEnable()
        {
            CaptureBaseScaleIfNeeded();
            _isHovered = false;
            _isPressed = false;
            transform.localScale = _baseScale;
            RefreshBorderImmediate();
        }

        private void OnDestroy()
        {
            if (_button != null)
                _button.onClick.RemoveListener(HandleClicked);
        }

        private void CaptureBaseScaleIfNeeded()
        {
            if (_baseScaleCaptured)
                return;

            _baseScale = transform.localScale;
            if (_baseScale.sqrMagnitude < 0.001f)
                _baseScale = Vector3.one;
            _baseScaleCaptured = true;
        }

        public void Configure(bool isBackAction, Graphic highlightBorder = null)
        {
            playBackSoundInsteadOfClick = isBackAction;
            if (highlightBorder != null)
                optionalHighlightBorder = highlightBorder;
            RefreshBorderImmediate();
        }

        public void SetToggledSelected(bool active)
        {
            _isToggledActive = active;
            RefreshBorderImmediate();
        }

        private void Update()
        {
            bool interactable = _selectable == null || _selectable.interactable;
            float mult = 1f;
            if (interactable)
            {
                if (_isPressed)
                    mult = pressedScale;
                else if (_isHovered || _isUiSelected)
                    mult = hoverScale;
                else if (_isToggledActive)
                    mult = 1.015f;
            }

            Vector3 target = _baseScale * mult;
            float step = 1f - Mathf.Exp(-transitionSpeed * Time.unscaledDeltaTime);
            transform.localScale = Vector3.Lerp(transform.localScale, target, step);
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            _isHovered = true;
            RefreshBorderImmediate();
            if (_selectable == null || _selectable.interactable)
            {
                if (GameAudioManager.Instance != null)
                    GameAudioManager.Instance.PlayUiHover();
            }
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            _isHovered = false;
            _isPressed = false;
            RefreshBorderImmediate();
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (_selectable == null || _selectable.interactable)
                _isPressed = true;
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            _isPressed = false;
        }

        public void OnSelect(BaseEventData eventData)
        {
            _isUiSelected = true;
            RefreshBorderImmediate();
        }

        public void OnDeselect(BaseEventData eventData)
        {
            _isUiSelected = false;
            RefreshBorderImmediate();
        }

        private void HandleClicked()
        {
            GameAudioManager mgr = GameAudioManager.EnsureInstance();
            if (mgr == null)
                return;

            if (playBackSoundInsteadOfClick)
                mgr.PlayUiBack();
            else
                mgr.PlayUiClick();
        }

        private void RefreshBorderImmediate()
        {
            if (optionalHighlightBorder == null)
                return;

            bool highlight = _isToggledActive || _isHovered || _isUiSelected;
            optionalHighlightBorder.color = highlight ? activeBorderColor : normalBorderColor;
        }
    }
}
