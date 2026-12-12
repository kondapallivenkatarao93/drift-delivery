using System;
using UnityEngine;

namespace DriftDelivery
{
    [Serializable]
    public class DeliverySaveData
    {
        public const int CurrentVersion = 1;

        public int version = CurrentVersion;
        public int totalScore;
        public int totalDeliveries;
        public int bestDeliveryScore;
        public float bestDeliveryTimeSeconds;

        public static DeliverySaveData CreateDefault()
        {
            return new DeliverySaveData
            {
                version = CurrentVersion,
                totalScore = 0,
                totalDeliveries = 0,
                bestDeliveryScore = 0,
                bestDeliveryTimeSeconds = 0f
            };
        }
    }

    /// <summary>
    /// WebGL-compatible, versioned persistent save system backed by PlayerPrefs JSON.
    /// Safely recovers from missing, empty, corrupted, or out-of-range save payloads.
    /// </summary>
    public static class DeliverySaveSystem
    {
        public const string DefaultSaveKey = "DriftDelivery.CareerSave.v1";

        public static DeliverySaveData Load(string saveKey = DefaultSaveKey)
        {
            if (string.IsNullOrEmpty(saveKey) || !PlayerPrefs.HasKey(saveKey))
                return DeliverySaveData.CreateDefault();

            string rawJson = PlayerPrefs.GetString(saveKey, string.Empty);
            if (TryParseAndSanitize(rawJson, out DeliverySaveData parsed))
                return parsed;

            return DeliverySaveData.CreateDefault();
        }

        public static bool TryParseAndSanitize(string rawJson, out DeliverySaveData result)
        {
            result = DeliverySaveData.CreateDefault();
            if (string.IsNullOrWhiteSpace(rawJson))
                return false;

            string trimmed = rawJson.Trim();
            if (!trimmed.StartsWith("{") || !trimmed.EndsWith("}"))
                return false;

            try
            {
                DeliverySaveData loaded = JsonUtility.FromJson<DeliverySaveData>(trimmed);
                if (loaded == null || loaded.version <= 0 || loaded.version > DeliverySaveData.CurrentVersion + 5)
                    return false;

                loaded.version = DeliverySaveData.CurrentVersion;
                loaded.totalScore = Mathf.Max(0, loaded.totalScore);
                loaded.totalDeliveries = Mathf.Max(0, loaded.totalDeliveries);
                loaded.bestDeliveryScore = Mathf.Max(0, loaded.bestDeliveryScore);

                if (float.IsNaN(loaded.bestDeliveryTimeSeconds) ||
                    float.IsInfinity(loaded.bestDeliveryTimeSeconds) ||
                    loaded.bestDeliveryTimeSeconds < 0f)
                {
                    loaded.bestDeliveryTimeSeconds = 0f;
                }

                result = loaded;
                return true;
            }
            catch (Exception)
            {
                result = DeliverySaveData.CreateDefault();
                return false;
            }
        }

        public static void Save(DeliverySaveData data, string saveKey = DefaultSaveKey)
        {
            if (data == null || string.IsNullOrEmpty(saveKey))
                return;

            data.version = DeliverySaveData.CurrentVersion;
            data.totalScore = Mathf.Max(0, data.totalScore);
            data.totalDeliveries = Mathf.Max(0, data.totalDeliveries);
            data.bestDeliveryScore = Mathf.Max(0, data.bestDeliveryScore);
            if (float.IsNaN(data.bestDeliveryTimeSeconds) || float.IsInfinity(data.bestDeliveryTimeSeconds) || data.bestDeliveryTimeSeconds < 0f)
                data.bestDeliveryTimeSeconds = 0f;

            string json = JsonUtility.ToJson(data, false);
            PlayerPrefs.SetString(saveKey, json);
            PlayerPrefs.Save();
        }

        public static DeliverySaveData RecordDelivery(
            int singleDeliveryScore,
            int addedScoreToCareerTotal,
            float deliveryDurationSeconds,
            string saveKey = DefaultSaveKey)
        {
            DeliverySaveData data = Load(saveKey);
            data.totalDeliveries += 1;
            data.totalScore = Mathf.Max(0, data.totalScore + Mathf.Max(0, addedScoreToCareerTotal));

            if (singleDeliveryScore > data.bestDeliveryScore)
                data.bestDeliveryScore = singleDeliveryScore;

            if (deliveryDurationSeconds > 0.05f &&
                (data.bestDeliveryTimeSeconds <= 0.001f || deliveryDurationSeconds < data.bestDeliveryTimeSeconds))
            {
                data.bestDeliveryTimeSeconds = Mathf.Round(deliveryDurationSeconds * 100f) / 100f;
            }

            Save(data, saveKey);
            return data;
        }

        public static void DeleteSave(string saveKey = DefaultSaveKey)
        {
            if (!string.IsNullOrEmpty(saveKey) && PlayerPrefs.HasKey(saveKey))
            {
                PlayerPrefs.DeleteKey(saveKey);
                PlayerPrefs.Save();
            }
        }
    }
}
