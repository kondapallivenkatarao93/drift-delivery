using System;
using System.IO;
using Fusion.Photon.Realtime;
using UnityEngine;

namespace DriftDelivery.Network
{
    [Serializable]
    internal class LocalPhotonSecretConfig
    {
        public string fusionAppId = string.Empty;
        public string fixedRegion = string.Empty;
    }

    /// <summary>
    /// Secret-safe Photon Fusion 2 App ID resolver and City.unity Solo-vs-Multiplayer mode coordinator.
    /// Preserves Solo Mode 100% intact when no NetworkRunner is active, and disables solo-only managers
    /// cleanly when City.unity loads inside an active Fusion multiplayer session.
    /// </summary>
    [DisallowMultipleComponent]
    public class NetworkBootstrap : MonoBehaviour
    {
        public const string EnvAppIdKey = "PHOTON_FUSION_APP_ID";
        public const string EnvRegionKey = "PHOTON_FUSION_REGION";
        public const string DefaultProductionRegion = "asia";
        public const string LocalPlayerPrefsAppIdKey = "DriftDelivery.LocalOnly.FusionAppId";
        public const string LocalPlayerPrefsRegionKey = "DriftDelivery.LocalOnly.FusionRegion";
        public const string EditorLocalSecretPath = "ProjectSettings/PhotonFusionLocalSecret.json";

        [Header("Solo Scene Objects to Deactivate in Multiplayer Mode")]
        [SerializeField] private GameObject[] soloOnlySceneObjects;
        [SerializeField] private GameObject multiplayerHudRoot;

        public bool IsMultiplayerActive { get; private set; }

        private void Awake()
        {
            Application.runInBackground = true;
            ApplyModeCoordination();
        }

        public void ApplyModeCoordination()
        {
            bool hasRunner = NetworkSessionManager.Instance != null && NetworkSessionManager.Instance.HasActiveRunner;
            IsMultiplayerActive = hasRunner;

            if (hasRunner)
            {
                DeactivateSoloSystemsForMultiplayer();
                if (multiplayerHudRoot != null)
                    multiplayerHudRoot.SetActive(true);
            }
            else
            {
                if (multiplayerHudRoot != null)
                    multiplayerHudRoot.SetActive(false);
            }
        }

        private void DeactivateSoloSystemsForMultiplayer()
        {
            if (soloOnlySceneObjects != null)
            {
                for (int i = 0; i < soloOnlySceneObjects.Length; i++)
                {
                    if (soloOnlySceneObjects[i] != null)
                        soloOnlySceneObjects[i].SetActive(false);
                }
            }

            // Defensive auto-discovery in case scene references were not manually populated
            DeliveryGameManager soloManager = FindAnyObjectByType<DeliveryGameManager>();
            if (soloManager != null)
                soloManager.gameObject.SetActive(false);

            DeliveryHUD soloHud = FindAnyObjectByType<DeliveryHUD>();
            if (soloHud != null)
                soloHud.gameObject.SetActive(false);

            DriftDebugHUD debugHud = FindAnyObjectByType<DriftDebugHUD>();
            if (debugHud != null)
                debugHud.gameObject.SetActive(false);

            VehicleVariantSwitcher switcher = FindAnyObjectByType<VehicleVariantSwitcher>();
            if (switcher != null)
                switcher.gameObject.SetActive(false);

            // Disable pre-placed solo cars (only NetworkObject-spawned cars remain active in multiplayer)
            CarController[] allCars = FindObjectsByType<CarController>();
            for (int i = 0; i < allCars.Length; i++)
            {
                CarController car = allCars[i];
                if (car != null && car.GetComponent<NetworkCarController>() == null)
                {
                    car.gameObject.SetActive(false);
                }
            }
        }

        public static string ResolveConfiguredAppId()
        {
            // 1. Environment variable (ideal for automated dual-client runs / CI)
            string envVal = Environment.GetEnvironmentVariable(EnvAppIdKey);
            if (IsValidAppIdFormat(envVal))
                return envVal.Trim();

            // 2. Git-ignored ProjectSettings/PhotonFusionLocalSecret.json (Editor & local Standalone dev)
            if (TryReadLocalSecretFile(out LocalPhotonSecretConfig localCfg) && IsValidAppIdFormat(localCfg.fusionAppId))
                return localCfg.fusionAppId.Trim();

            // 3. Local-machine PlayerPrefs (supports WebGL browser local entry without committing secrets)
            if (PlayerPrefs.HasKey(LocalPlayerPrefsAppIdKey))
            {
                string prefVal = PlayerPrefs.GetString(LocalPlayerPrefsAppIdKey, string.Empty);
                if (IsValidAppIdFormat(prefVal))
                    return prefVal.Trim();
            }

            // 4. Git-ignored PhotonAppSettings.asset (if developer pasted it in Fusion Hub)
            if (PhotonAppSettings.TryGetGlobal(out PhotonAppSettings globalSettings) &&
                globalSettings != null &&
                globalSettings.AppSettings != null &&
                IsValidAppIdFormat(globalSettings.AppSettings.AppIdFusion))
            {
                return globalSettings.AppSettings.AppIdFusion.Trim();
            }

            return string.Empty;
        }

        public static string ResolveConfiguredRegion()
        {
            string envReg = Environment.GetEnvironmentVariable(EnvRegionKey);
            if (!string.IsNullOrWhiteSpace(envReg))
                return envReg.Trim();

            if (TryReadLocalSecretFile(out LocalPhotonSecretConfig localCfg) && !string.IsNullOrWhiteSpace(localCfg.fixedRegion))
                return localCfg.fixedRegion.Trim();

            if (PlayerPrefs.HasKey(LocalPlayerPrefsRegionKey))
            {
                string prefReg = PlayerPrefs.GetString(LocalPlayerPrefsRegionKey, string.Empty);
                if (!string.IsNullOrWhiteSpace(prefReg))
                    return prefReg.Trim();
            }

            return string.Empty;
        }

        public static bool HasValidAppId()
        {
            return IsValidAppIdFormat(ResolveConfiguredAppId());
        }

        public static bool IsValidAppIdFormat(string candidate)
        {
            if (string.IsNullOrWhiteSpace(candidate))
                return false;

            return Guid.TryParse(candidate.Trim(), out Guid parsed) && parsed != Guid.Empty;
        }

        public static bool SaveLocalAppId(string appId, string optionalRegion = "")
        {
            if (!IsValidAppIdFormat(appId))
                return false;

            string cleanId = appId.Trim();
            string cleanReg = string.IsNullOrWhiteSpace(optionalRegion) ? string.Empty : optionalRegion.Trim();

            PlayerPrefs.SetString(LocalPlayerPrefsAppIdKey, cleanId);
            if (!string.IsNullOrEmpty(cleanReg))
                PlayerPrefs.SetString(LocalPlayerPrefsRegionKey, cleanReg);
            PlayerPrefs.Save();

#if UNITY_EDITOR
            try
            {
                var cfg = new LocalPhotonSecretConfig
                {
                    fusionAppId = cleanId,
                    fixedRegion = cleanReg
                };
                File.WriteAllText(EditorLocalSecretPath, JsonUtility.ToJson(cfg, true));
            }
            catch (Exception)
            {
                // Ignore disk write failures outside Editor workspace
            }
#endif
            return true;
        }

        public static FusionAppSettings BuildRuntimeAppSettings()
        {
            FusionAppSettings baseSettings = null;
            if (PhotonAppSettings.TryGetGlobal(out PhotonAppSettings globalAsset) && globalAsset != null && globalAsset.AppSettings != null)
            {
                baseSettings = globalAsset.AppSettings.GetCopy();
            }
            else
            {
                baseSettings = new FusionAppSettings();
            }

            string resolvedAppId = ResolveConfiguredAppId();
            if (!string.IsNullOrEmpty(resolvedAppId))
                baseSettings.AppIdFusion = resolvedAppId;

            string resolvedRegion = ResolveConfiguredRegion();
            if (!string.IsNullOrEmpty(resolvedRegion))
                baseSettings.FixedRegion = resolvedRegion;
            else if (string.IsNullOrWhiteSpace(baseSettings.FixedRegion))
                baseSettings.FixedRegion = DefaultProductionRegion;

            return baseSettings;
        }

        private static bool TryReadLocalSecretFile(out LocalPhotonSecretConfig config)
        {
            config = null;
            try
            {
                if (!File.Exists(EditorLocalSecretPath))
                    return false;

                string raw = File.ReadAllText(EditorLocalSecretPath);
                if (string.IsNullOrWhiteSpace(raw))
                    return false;

                config = JsonUtility.FromJson<LocalPhotonSecretConfig>(raw);
                return config != null;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
