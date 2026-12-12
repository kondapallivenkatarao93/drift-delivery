using System;
using System.Collections;
using TMPro;
using UnityEngine;

namespace DriftDelivery
{
    /// <summary>
    /// Drift Delivery Phase 7 Visual Identity & UI Style System.
    /// Primary: Deep Navy Blue | Secondary: Electric Cyan | Accent: Racing Orange | Highlight: Bright Yellow |
    /// Text: White | Success: Green | Warning/Danger: Red.
    /// </summary>
    public static class DriftUITheme
    {
        // Phase 7 Visual Identity Tokens
        public static readonly Color DeepNavyPrimary   = new Color(0.027f, 0.082f, 0.169f, 0.94f); // #07152B — Primary dark translucent panels
        public static readonly Color DeepNavyElevated  = new Color(0.051f, 0.145f, 0.282f, 0.96f); // #0D2548 — Elevated cards & headers
        public static readonly Color ElectricCyan      = new Color(0.098f, 0.925f, 1.000f, 1.00f); // #19ECFF — Secondary cyan outlines & fills
        public static readonly Color RacingOrange      = new Color(1.000f, 0.478f, 0.102f, 1.00f); // #FF7A1A — Accent racing orange
        public static readonly Color BrightYellow      = new Color(1.000f, 0.894f, 0.220f, 1.00f); // #FFE438 — Highlight yellow CTA & active tabs
        public static readonly Color EmeraldSuccess    = new Color(0.125f, 0.941f, 0.533f, 1.00f); // #20F088 — Success, Ready, Equipped, Delivery
        public static readonly Color FailureRed        = new Color(1.000f, 0.271f, 0.243f, 1.00f); // #FF453E — Warning, Rival ribbon, Parcel Stolen

        // Backwards-Compatible Palette Aliases
        public static readonly Color ElectricBlue      = new Color(0.090f, 0.560f, 1.000f, 1.00f); // #178FFF — Local player YOU ribbon
        public static readonly Color ElectricBlueDeep  = new Color(0.055f, 0.245f, 0.510f, 1.00f); // #0E3E82 — Resting navy-blue button
        public static readonly Color ArcadeOrange      = RacingOrange;
        public static readonly Color NeonCyan          = ElectricCyan;
        public static readonly Color WarningYellow     = BrightYellow;

        // Layered Dark Panel Surfaces (high contrast >= 7:1 with white text)
        public static readonly Color ScrimBackdrop     = new Color(0.020f, 0.055f, 0.118f, 0.84f);
        public static readonly Color PanelDark         = DeepNavyPrimary;
        public static readonly Color PanelElevated     = DeepNavyElevated;
        public static readonly Color PanelSubtle       = new Color(0.075f, 0.184f, 0.345f, 0.92f);
        public static readonly Color ButtonNeutral     = new Color(0.078f, 0.188f, 0.349f, 0.96f);

        // Typography Colors
        public static readonly Color TextPrimary       = new Color(1.000f, 1.000f, 1.000f, 1.00f);
        public static readonly Color TextSecondary     = new Color(0.745f, 0.847f, 0.957f, 1.00f);
        public static readonly Color TextMuted         = new Color(0.490f, 0.620f, 0.776f, 1.00f);
        public static readonly Color TextDarkOnBright  = new Color(0.035f, 0.078f, 0.145f, 1.00f);

        // Standard 1080p Reference Type Scale
        public const float FontCaption = 15f;
        public const float FontBody    = 19f;
        public const float FontLabel   = 24f;
        public const float FontHeading = 34f;
        public const float FontDisplay = 52f;

        public static void ApplyVerticalGradient(TMP_Text label, Color topColor, Color bottomColor)
        {
            if (label == null)
                return;

            label.enableVertexGradient = true;
            label.colorGradient = new VertexGradient(topColor, topColor, bottomColor, bottomColor);
        }

        // Unscaled Easing Curves (work identically during Gameplay and Time.timeScale = 0 Pause)
        public static float OutCubic(float t)
        {
            t = Mathf.Clamp01(t);
            float inv = 1f - t;
            return 1f - inv * inv * inv;
        }

        public static float OutBack(float t)
        {
            t = Mathf.Clamp01(t);
            const float c1 = 1.70158f;
            const float c3 = c1 + 1f;
            float tm1 = t - 1f;
            return 1f + c3 * tm1 * tm1 * tm1 + c1 * tm1 * tm1;
        }

        public static IEnumerator TweenUnscaled(float duration, Action<float> apply, Func<float, float> ease = null)
        {
            if (duration <= 0.001f)
            {
                apply?.Invoke(1f);
                yield break;
            }

            Func<float, float> fn = ease ?? OutCubic;
            for (float t = 0f; t < 1f; t += Time.unscaledDeltaTime / duration)
            {
                apply?.Invoke(fn(t));
                yield return null;
            }

            apply?.Invoke(1f);
        }
    }
}
