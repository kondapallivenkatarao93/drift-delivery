using UnityEditor;
using UnityEditor.Build;
using UnityEditor.WebGL;
using UnityEngine;

namespace DriftDelivery.Editor
{
    /// <summary>
    /// Applies and audits Unity 6 WebGL production release settings for Drift Delivery,
    /// balancing compact Brotli/Wasm2023 download size with Photon Fusion 2 IL2CPP & WebSocket compatibility.
    /// </summary>
    public static class WebOptimizer
    {
        [MenuItem("Tools/Apply Web Release Settings")]
        public static void ApplyWebReleaseSettings()
        {
            var webTarget = NamedBuildTarget.WebGL;

            // 1. Brotli compression (served with Content-Encoding: br over HTTPS / localhost)
            PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Brotli;
            PlayerSettings.WebGL.decompressionFallback = false;

            // 2. IL2CPP & Managed Stripping (paired with Assets/_Game/link.xml for Photon Fusion 2)
            PlayerSettings.SetIl2CppCodeGeneration(webTarget, Il2CppCodeGeneration.OptimizeSize);
            PlayerSettings.SetManagedStrippingLevel(webTarget, ManagedStrippingLevel.Medium);
            PlayerSettings.SetApiCompatibilityLevel(webTarget, ApiCompatibilityLevel.NET_Standard);
            PlayerSettings.stripEngineCode = true;
            PlayerSettings.stripUnusedMeshComponents = true;

            // 3. Modern WebAssembly 2023 (SIMD + native Wasm exceptions) & IndexedDB caching
            PlayerSettings.WebGL.wasm2023 = true;
            PlayerSettings.WebGL.exceptionSupport = WebGLExceptionSupport.ExplicitlyThrownExceptionsOnly;
            PlayerSettings.WebGL.debugSymbolMode = WebGLDebugSymbolMode.Off;
            PlayerSettings.WebGL.dataCaching = true;

            // 4. WebAssembly Linear Heap Sizing (256 MB initial avoids mid-race memory.grow stalls)
            PlayerSettings.WebGL.initialMemorySize = 256;
            PlayerSettings.WebGL.maximumMemorySize = 2048;
            PlayerSettings.WebGL.memoryGrowthMode = WebGLMemoryGrowthMode.Geometric;

            // 5. Emscripten Wasm Size Optimization & Browser requestAnimationFrame Pacing
            UserBuildSettings.codeOptimization = WasmCodeOptimization.DiskSize;
            PlayerSettings.runInBackground = true;
            Application.targetFrameRate = -1;
            QualitySettings.vSyncCount = 0;

            AssetDatabase.SaveAssets();
            Debug.Log("[WebOptimizer] Applied Drift Delivery WebGL release settings successfully.");
        }

        [MenuItem("Tools/Audit Web Readiness")]
        public static void AuditWebReadiness()
        {
            var webTarget = NamedBuildTarget.WebGL;
            Debug.Log(string.Format(
                "[WebOptimizer Audit] Compression={0} Fallback={1} IL2CPP={2} Stripping={3} API={4} Wasm2023={5} Heap={6}-{7}MB ({8}) CodeOpt={9}",
                PlayerSettings.WebGL.compressionFormat,
                PlayerSettings.WebGL.decompressionFallback,
                PlayerSettings.GetIl2CppCodeGeneration(webTarget),
                PlayerSettings.GetManagedStrippingLevel(webTarget),
                PlayerSettings.GetApiCompatibilityLevel(webTarget),
                PlayerSettings.WebGL.wasm2023,
                PlayerSettings.WebGL.initialMemorySize,
                PlayerSettings.WebGL.maximumMemorySize,
                PlayerSettings.WebGL.memoryGrowthMode,
                UserBuildSettings.codeOptimization));
        }
    }
}
