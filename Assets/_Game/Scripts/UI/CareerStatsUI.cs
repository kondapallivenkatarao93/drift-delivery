using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DriftDelivery
{
    /// <summary>
    /// Dedicated Career Statistics screen reading versioned DeliverySaveSystem data (100% backwards-compatible).
    /// Displays Total Deliveries, Total Score, Best Delivery Score, Best Delivery Time, Average Score,
    /// Courier Rank progression, and a safe two-step Reset Career Progress confirmation.
    /// </summary>
    [DisallowMultipleComponent]
    public class CareerStatsUI : MonoBehaviour
    {
        [SerializeField] private TMP_Text courierRankBadgeText;
        [SerializeField] private TMP_Text totalDeliveriesValueText;
        [SerializeField] private TMP_Text totalScoreValueText;
        [SerializeField] private TMP_Text bestDeliveryScoreValueText;
        [SerializeField] private TMP_Text bestDeliveryTimeValueText;
        [SerializeField] private TMP_Text averageScoreValueText;

        [SerializeField] private Button resetProgressButton;
        [SerializeField] private TMP_Text resetProgressButtonLabel;
        [SerializeField] private Button closeButton;

        public event Action OnCareerStatsClosed;
        public event Action OnCareerReset;

        private bool _awaitingResetConfirm;
        private float _confirmTimeout;

        private void Awake()
        {
            if (resetProgressButton != null)
                resetProgressButton.onClick.AddListener(HandleResetClicked);
            if (closeButton != null)
                closeButton.onClick.AddListener(ClosePanel);
        }

        private void Update()
        {
            if (_awaitingResetConfirm)
            {
                _confirmTimeout -= Time.unscaledDeltaTime;
                if (_confirmTimeout <= 0f)
                {
                    _awaitingResetConfirm = false;
                    UpdateResetButtonVisual();
                }
            }
        }

        public void OpenCareerStats()
        {
            _awaitingResetConfirm = false;
            gameObject.SetActive(true);
            RefreshStats();
        }

        public void ClosePanel()
        {
            _awaitingResetConfirm = false;
            gameObject.SetActive(false);
            OnCareerStatsClosed?.Invoke();
        }

        public void RefreshStats()
        {
            DeliverySaveData save = DeliverySaveSystem.Load();

            if (totalDeliveriesValueText != null)
                totalDeliveriesValueText.text = string.Format("{0:N0}", save.totalDeliveries);
            if (totalScoreValueText != null)
                totalScoreValueText.text = string.Format("{0:N0} PTS", save.totalScore);
            if (bestDeliveryScoreValueText != null)
                bestDeliveryScoreValueText.text = string.Format("{0:N0} PTS", save.bestDeliveryScore);

            if (bestDeliveryTimeValueText != null)
            {
                bestDeliveryTimeValueText.text = save.bestDeliveryTimeSeconds > 0.01f
                    ? string.Format("{0:0.00} s", save.bestDeliveryTimeSeconds)
                    : "--";
            }

            if (averageScoreValueText != null)
            {
                int avg = save.totalDeliveries > 0 ? Mathf.RoundToInt((float)save.totalScore / save.totalDeliveries) : 0;
                averageScoreValueText.text = string.Format("{0:N0} PTS / RUN", avg);
            }

            if (courierRankBadgeText != null)
            {
                string rank;
                Color rankCol;
                if (save.totalDeliveries >= 25 || save.totalScore >= 35000)
                {
                    rank = "RANK: LEGENDARY DRIFT COURIER";
                    rankCol = DriftUITheme.WarningYellow;
                }
                else if (save.totalDeliveries >= 10 || save.totalScore >= 12000)
                {
                    rank = "RANK: EXPRESS DRIFT ACE";
                    rankCol = DriftUITheme.EmeraldSuccess;
                }
                else if (save.totalDeliveries >= 3 || save.totalScore >= 3000)
                {
                    rank = "RANK: STREET COURIER";
                    rankCol = DriftUITheme.NeonCyan;
                }
                else
                {
                    rank = "RANK: ROOKIE COURIER";
                    rankCol = DriftUITheme.TextSecondary;
                }

                courierRankBadgeText.text = rank;
                courierRankBadgeText.color = rankCol;
            }

            UpdateResetButtonVisual();
        }

        private void HandleResetClicked()
        {
            if (!_awaitingResetConfirm)
            {
                _awaitingResetConfirm = true;
                _confirmTimeout = 3.5f;
                UpdateResetButtonVisual();
                return;
            }

            _awaitingResetConfirm = false;
            DeliverySaveSystem.DeleteSave();
            RefreshStats();
            OnCareerReset?.Invoke();
        }

        private void UpdateResetButtonVisual()
        {
            if (resetProgressButtonLabel != null)
            {
                resetProgressButtonLabel.text = _awaitingResetConfirm
                    ? "CONFIRM WIPE CAREER SAVE?"
                    : "RESET CAREER PROGRESS";
            }

            if (resetProgressButton != null)
            {
                Image img = resetProgressButton.GetComponent<Image>();
                if (img != null)
                    img.color = _awaitingResetConfirm ? DriftUITheme.FailureRed : new Color(0.28f, 0.14f, 0.18f, 0.95f);
            }
        }
    }
}
