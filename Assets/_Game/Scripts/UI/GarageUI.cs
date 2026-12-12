using System;
using DriftDelivery.Network;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DriftDelivery
{
    /// <summary>
    /// Phase 7 3D Vehicle Garage & Selection screen.
    /// Reads real CarStats ScriptableObject data (DefaultCarStats & HatchbackCarStats) without altering physics,
    /// supports Left thumbnail cards, Previous/Next vehicle cycling, 360-degree turntable drag & spin buttons,
    /// Selected state confirmation, and Back navigation.
    /// </summary>
    [DisallowMultipleComponent]
    public class GarageUI : MonoBehaviour
    {
        [Header("Data & Showroom")]
        [SerializeField] private CarStats sedanStats;
        [SerializeField] private CarStats hatchbackStats;
        [SerializeField] private MenuShowroomController showroom;

        [Header("Vehicle Selection, Prev/Next & Back Controls")]
        [SerializeField] private Button selectSedanTabButton;
        [SerializeField] private Button selectHatchbackTabButton;
        [SerializeField] private Button prevVehicleButton;
        [SerializeField] private Button nextVehicleButton;
        [SerializeField] private Button rotateLeftButton;
        [SerializeField] private Button rotateRightButton;
        [SerializeField] private Button confirmSelectionButton;
        [SerializeField] private TMP_Text confirmButtonLabel;
        [SerializeField] private Sprite selectedBtnSprite;
        [SerializeField] private Sprite equipBtnSprite;
        [SerializeField] private Button cancelReturnButton;

        [Header("Vehicle Card Visual Highlights")]
        [SerializeField] private Image sedanCardOutline;
        [SerializeField] private Image hatchbackCardOutline;
        [SerializeField] private GameObject sedanEquippedBadge;
        [SerializeField] private GameObject hatchbackEquippedBadge;

        [Header("Top Header Career Badges")]
        [SerializeField] private TMP_Text headerTotalScoreText;
        [SerializeField] private TMP_Text headerTotalDeliveriesText;

        [Header("Stat Readouts & Animated Bars")]
        [SerializeField] private TMP_Text vehicleTitleText;
        [SerializeField] private TMP_Text vehicleClassSubtitleText;
        [SerializeField] private TMP_Text selectionStatusBadgeText;

        [SerializeField] private TMP_Text maxSpeedValueText;
        [SerializeField] private RectTransform maxSpeedBarFill;

        [SerializeField] private TMP_Text accelerationValueText;
        [SerializeField] private RectTransform accelerationBarFill;

        [SerializeField] private TMP_Text handlingValueText;
        [SerializeField] private RectTransform handlingBarFill;

        [SerializeField] private TMP_Text driftValueText;
        [SerializeField] private RectTransform driftBarFill;

        [SerializeField] private TMP_Text handlingNotesText;

        public event Action<int> OnVehicleConfirmed;
        public event Action OnGarageClosed;

        private int _initialConfirmedIndex;
        private int _stagedVariantIndex;

        private float _curSpeedFill;
        private float _curAccelFill;
        private float _curHandlingFill;
        private float _curDriftFill;

        private float _targetSpeedFill;
        private float _targetAccelFill;
        private float _targetHandlingFill;
        private float _targetDriftFill;

        public int StagedVariantIndex => _stagedVariantIndex;

        private void Awake()
        {
            if (selectSedanTabButton != null)
                selectSedanTabButton.onClick.AddListener(() => PreviewVariant(0));
            if (selectHatchbackTabButton != null)
                selectHatchbackTabButton.onClick.AddListener(() => PreviewVariant(1));

            if (prevVehicleButton != null)
                prevVehicleButton.onClick.AddListener(() => CycleVariant(-1));
            if (nextVehicleButton != null)
                nextVehicleButton.onClick.AddListener(() => CycleVariant(1));

            if (rotateLeftButton != null)
                rotateLeftButton.onClick.AddListener(() => { if (showroom != null) showroom.NudgeRotation(-36f); });
            if (rotateRightButton != null)
                rotateRightButton.onClick.AddListener(() => { if (showroom != null) showroom.NudgeRotation(36f); });

            if (confirmSelectionButton != null)
                confirmSelectionButton.onClick.AddListener(EquipStagedVehicle);
            if (cancelReturnButton != null)
                cancelReturnButton.onClick.AddListener(NavigateBack);
        }

        public void OpenGarage()
        {
            _initialConfirmedIndex = Mathf.Clamp(SoloSessionConfig.SelectedVehicleVariantIndex, 0, 1);
            _stagedVariantIndex = _initialConfirmedIndex;

            gameObject.SetActive(true);
            if (showroom != null)
            {
                showroom.SetGarageInspectionMode(true);
                showroom.SetPreviewVehicle(_stagedVariantIndex, playPop: false);
            }

            RefreshHeaderBadges();
            RefreshStatsFromData(_stagedVariantIndex, instantBars: false);
        }

        public void CycleVariant(int delta)
        {
            int next = (_stagedVariantIndex + delta) % 2;
            if (next < 0) next += 2;
            PreviewVariant(next);
        }

        public void PreviewVariant(int variantIndex)
        {
            _stagedVariantIndex = Mathf.Clamp(variantIndex, 0, 1);
            if (showroom != null)
                showroom.SetPreviewVehicle(_stagedVariantIndex, playPop: true);

            RefreshStatsFromData(_stagedVariantIndex, instantBars: false);
        }

        public void EquipStagedVehicle()
        {
            SoloSessionConfig.SelectedVehicleVariantIndex = _stagedVariantIndex;
            SoloSessionConfig.HasExplicitSelection = true;
            _initialConfirmedIndex = _stagedVariantIndex;

            if (NetworkPlayer.Local != null)
                NetworkPlayer.Local.RequestSelectCarVariant(_stagedVariantIndex);

            RefreshStatsFromData(_stagedVariantIndex, instantBars: false);
            OnVehicleConfirmed?.Invoke(_stagedVariantIndex);
        }

        // Preserves Phase 6 scripted test compatibility
        public void ConfirmAndReturn()
        {
            EquipStagedVehicle();
            NavigateBack();
        }

        public void CancelAndReturn()
        {
            NavigateBack();
        }

        public void NavigateBack()
        {
            if (showroom != null)
            {
                showroom.SetPreviewVehicle(SoloSessionConfig.SelectedVehicleVariantIndex, playPop: false);
                showroom.SetGarageInspectionMode(false);
            }

            gameObject.SetActive(false);
            OnGarageClosed?.Invoke();
        }

        private void Update()
        {
            float step = 1f - Mathf.Exp(-11f * Time.unscaledDeltaTime);
            _curSpeedFill = Mathf.Lerp(_curSpeedFill, _targetSpeedFill, step);
            _curAccelFill = Mathf.Lerp(_curAccelFill, _targetAccelFill, step);
            _curHandlingFill = Mathf.Lerp(_curHandlingFill, _targetHandlingFill, step);
            _curDriftFill = Mathf.Lerp(_curDriftFill, _targetDriftFill, step);

            ApplyBarAnchor(maxSpeedBarFill, _curSpeedFill);
            ApplyBarAnchor(accelerationBarFill, _curAccelFill);
            ApplyBarAnchor(handlingBarFill, _curHandlingFill);
            ApplyBarAnchor(driftBarFill, _curDriftFill);
        }

        private static void ApplyBarAnchor(RectTransform fillRect, float normalized01)
        {
            if (fillRect == null)
                return;

            Vector2 max = fillRect.anchorMax;
            max.x = Mathf.Clamp01(normalized01);
            fillRect.anchorMax = max;
        }

        private void RefreshHeaderBadges()
        {
            DeliverySaveData save = DeliverySaveSystem.Load();
            if (headerTotalScoreText != null)
                headerTotalScoreText.text = string.Format("{0:N0}", save.totalScore);
            if (headerTotalDeliveriesText != null)
                headerTotalDeliveriesText.text = string.Format("{0:N0}", save.totalDeliveries);
        }

        private void RefreshStatsFromData(int variantIndex, bool instantBars)
        {
            bool isHatch = variantIndex == 1;
            int equippedIdx = Mathf.Clamp(SoloSessionConfig.SelectedVehicleVariantIndex, 0, 1);
            bool isEquipped = variantIndex == equippedIdx;
            CarStats s = isHatch ? hatchbackStats : sedanStats;

            UpdateTabVisuals(isHatch, equippedIdx);

            if (vehicleTitleText != null)
                vehicleTitleText.text = isHatch ? "SPORTS HATCHBACK" : "SPORTS SEDAN";

            if (vehicleClassSubtitleText != null)
            {
                vehicleClassSubtitleText.text = isHatch
                    ? "COMPACT URBAN AGILITY  •  RWD"
                    : "PRECISION DRIFT TOURER  •  RWD";
            }

            if (selectionStatusBadgeText != null)
            {
                selectionStatusBadgeText.text = isEquipped
                    ? "EQUIPPED FOR SOLO & 1v1"
                    : "PREVIEWING — CLICK SELECT TO EQUIP";
                selectionStatusBadgeText.color = isEquipped ? DriftUITheme.EmeraldSuccess : DriftUITheme.BrightYellow;
            }

            if (confirmSelectionButton != null)
            {
                Image btnImg = confirmSelectionButton.GetComponent<Image>();
                if (btnImg != null)
                {
                    if (isEquipped && selectedBtnSprite != null)
                    {
                        btnImg.sprite = selectedBtnSprite;
                        btnImg.color = Color.white;
                    }
                    else if (!isEquipped && equipBtnSprite != null)
                    {
                        btnImg.sprite = equipBtnSprite;
                        btnImg.color = Color.white;
                    }
                    else
                    {
                        btnImg.color = isEquipped ? DriftUITheme.EmeraldSuccess : DriftUITheme.BrightYellow;
                    }
                }
            }

            if (confirmButtonLabel != null)
            {
                confirmButtonLabel.text = isEquipped ? "SELECTED" : "SELECT VEHICLE";
                confirmButtonLabel.color = DriftUITheme.TextDarkOnBright;
            }

            if (s == null)
                return;

            // 1. Max Speed (directly from CarStats.maxSpeed)
            _targetSpeedFill = Mathf.Clamp01(s.maxSpeed / 120f);
            float speedRating = Mathf.Clamp(_targetSpeedFill * 10f, 1f, 9.9f);
            if (maxSpeedValueText != null)
                maxSpeedValueText.SetText("{0:0.0}  ({1:0} km/h)", speedRating, s.maxSpeed);

            // 2. Acceleration (actual torque-to-mass ratio in N*m/kg)
            float torquePerKg = s.accelerationTorque / Mathf.Max(500f, s.vehicleMass);
            _targetAccelFill = Mathf.Clamp01(Mathf.InverseLerp(1.55f, 3.25f, torquePerKg));
            float accelRating = Mathf.Clamp(_targetAccelFill * 10f, 1f, 9.9f);
            if (accelerationValueText != null)
                accelerationValueText.SetText("{0:0.0}  ({1:0} N·m)", accelRating, s.accelerationTorque);

            // 3. Handling (actual steering angle, steering sensitivity, and front lateral grip)
            float handlingNorm = Mathf.Clamp01(
                (s.maxSteeringAngle / 42f) * 0.35f +
                (s.steeringSensitivity / 15f) * 0.35f +
                (s.frontWheelGrip / 2.6f) * 0.30f
            );
            _targetHandlingFill = handlingNorm;
            float handlingRating = Mathf.Clamp(handlingNorm * 10f, 1f, 9.9f);
            if (handlingValueText != null)
                handlingValueText.SetText("{0:0.0}  ({1:0}°)", handlingRating, s.maxSteeringAngle);

            // 4. Drift Characteristics (actual rear grip drop & drift momentum assist)
            float slipDropRatio = 1f - (s.rearWheelDriftGrip / Mathf.Max(0.5f, s.rearWheelGrip));
            float driftNorm = Mathf.Clamp01(slipDropRatio * 1.35f + (s.driftMomentumAssist / 9000f) * 0.25f);
            _targetDriftFill = driftNorm;
            float driftRating = Mathf.Clamp(driftNorm * 10f, 1f, 9.9f);
            if (driftValueText != null)
                driftValueText.SetText("{0:0.0}", driftRating);

            if (handlingNotesText != null)
            {
                handlingNotesText.text = isHatch
                    ? string.Format(
                        "{0:0} kg nimble chassis • {1:0.0} steer response • snappy urban corners & bump-to-steal pursuits.",
                        s.vehicleMass, s.steeringSensitivity)
                    : string.Format(
                        "{0:0} kg balanced RWD coupe • {1:0} N·m torque • sustained high-angle combo drifts.",
                        s.vehicleMass, s.accelerationTorque);
            }

            if (instantBars)
            {
                _curSpeedFill = _targetSpeedFill;
                _curAccelFill = _targetAccelFill;
                _curHandlingFill = _targetHandlingFill;
                _curDriftFill = _targetDriftFill;
            }
        }

        private void UpdateTabVisuals(bool stagedIsHatch, int equippedIdx)
        {
            if (sedanCardOutline != null)
                sedanCardOutline.color = !stagedIsHatch ? DriftUITheme.BrightYellow : new Color(0.10f, 0.45f, 0.72f, 0.75f);
            if (hatchbackCardOutline != null)
                hatchbackCardOutline.color = stagedIsHatch ? DriftUITheme.BrightYellow : new Color(0.10f, 0.45f, 0.72f, 0.75f);

            if (sedanEquippedBadge != null)
                sedanEquippedBadge.SetActive(equippedIdx == 0);
            if (hatchbackEquippedBadge != null)
                hatchbackEquippedBadge.SetActive(equippedIdx == 1);

            if (selectSedanTabButton != null)
            {
                ArcadeButtonFeedback fb = selectSedanTabButton.GetComponent<ArcadeButtonFeedback>();
                if (fb != null) fb.SetToggledSelected(!stagedIsHatch);
            }

            if (selectHatchbackTabButton != null)
            {
                ArcadeButtonFeedback fb = selectHatchbackTabButton.GetComponent<ArcadeButtonFeedback>();
                if (fb != null) fb.SetToggledSelected(stagedIsHatch);
            }
        }
    }
}
