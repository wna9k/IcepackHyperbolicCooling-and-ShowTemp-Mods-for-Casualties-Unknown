using System;
using System.Collections.Generic;
using System.Globalization;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace ShowTemp
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public class Plugin : BaseUnityPlugin
    {
        public const string PluginGuid = "com.multitool.showtemp";
        public const string PluginName = "ShowTemp";
        public const string PluginVersion = "1.5.0";

        internal static ConfigEntry<float> RateColorThreshold;

        internal static float CurrentRate { get; private set; }

        private struct TempSample
        {
            public float time;
            public float temperature;
        }

        private const float RateWindowSeconds = 1f;
        private const float RateSmoothingSeconds = 0.35f;

        private static readonly List<TempSample> samples = new List<TempSample>(128);
        private static Body trackedBody;
        private static float smoothedRate;

        private void Awake()
        {
            RateColorThreshold = Config.Bind(
                "Indicator",
                "ColorThresholdDegPerSec",
                0.1f,
                "Порог цвета индикатора (°/с). В пределах ±порога индикатор белый, " +
                "быстрее охлаждение - синий, быстрее нагрев - красный.");

            var harmony = new Harmony(PluginGuid);
            harmony.PatchAll(typeof(Plugin).Assembly);

            Logger.LogInfo(
                $"{PluginName} v{PluginVersion} loaded. Indicator threshold={RateColorThreshold.Value} deg/s.");
        }

        private void Update()
        {
            UpdateTemperatureRate();
        }

        private void UpdateTemperatureRate()
        {
            if (PlayerCamera.main == null || WorldGeneration.world == null ||
                WorldGeneration.world.generatingWorld || WorldGeneration.world.cutsceneActive)
            {
                ResetRateTracking();
                return;
            }

            Body body = PlayerCamera.main.body;
            if (body == null)
            {
                ResetRateTracking();
                return;
            }

            if (body != trackedBody)
            {
                trackedBody = body;
                samples.Clear();
                smoothedRate = 0f;
                CurrentRate = 0f;
            }

            float dt = Time.deltaTime;
            if (dt <= 0f)
            {
                return;
            }

            float now = Time.time;
            float temperature = body.temperature;

            // Защита от телепорта температуры (загрузка сейва / респавн): не показываем
            // огромную скорость на скачке.
            if (samples.Count > 0)
            {
                TempSample last = samples[samples.Count - 1];
                if (Mathf.Abs(temperature - last.temperature) > 5f)
                {
                    samples.Clear();
                }
            }

            samples.Add(new TempSample { time = now, temperature = temperature });

            // Держим один сэмпл чуть старше окна, чтобы интервал был максимально близок к 1 с.
            while (samples.Count > 2 && now - samples[1].time > RateWindowSeconds)
            {
                samples.RemoveAt(0);
            }

            TempSample first = samples[0];
            float span = now - first.time;
            if (span > 0.05f)
            {
                float rawRate = (temperature - first.temperature) / span;
                float alpha = 1f - Mathf.Exp(-dt / RateSmoothingSeconds);
                smoothedRate += (rawRate - smoothedRate) * alpha;
            }

            CurrentRate = smoothedRate;
        }

        private void ResetRateTracking()
        {
            trackedBody = null;
            samples.Clear();
            smoothedRate = 0f;
            CurrentRate = 0f;
        }
    }

    /// <summary>
    /// Дорисовывает рядом с отображаемой температурой тела индикатор скорости её изменения.
    /// </summary>
    [HarmonyPatch(typeof(WoundView), "UpdateView")]
    internal static class WoundViewRateIndicatorPatch
    {
        private static TextMeshProUGUI rateText;
        private static TextMeshProUGUI sourceText;

        [HarmonyPostfix]
        private static void Postfix(WoundView __instance)
        {
            if (__instance == null || __instance.tempText == null)
            {
                return;
            }

            EnsureIndicator(__instance);

            if (rateText == null)
            {
                return;
            }

            float rate = Plugin.CurrentRate;
            if (Mathf.Abs(rate) < 0.005f)
            {
                rate = 0f;
            }

            rateText.text = rate.ToString("+0.00;-0.00;0.00", CultureInfo.InvariantCulture) + "°/с";

            float threshold = Mathf.Max(0f, Plugin.RateColorThreshold.Value);
            Color baseColor = __instance.normalTextColor;
            baseColor.a = 1f;
            if (baseColor.r + baseColor.g + baseColor.b < 0.05f)
            {
                baseColor = new Color(0.35f, 0.95f, 0.55f, 1f);
            }

            Color color;
            if (rate < -threshold)
            {
                color = new Color(0.35f, 0.65f, 1f, 1f); // быстрее охлаждение - синий
            }
            else if (rate > threshold)
            {
                color = new Color(1f, 0.3f, 0.3f, 1f); // быстрее нагрев - красный
            }
            else
            {
                color = baseColor; // обычный цвет текста монитора (зеленоватый)
            }

            rateText.color = color;
        }

        private static void EnsureIndicator(WoundView view)
        {
            TextMeshProUGUI source = view.tempText;

            if (rateText != null && sourceText == source && rateText.transform.parent == source.transform)
            {
                return;
            }

            if (rateText != null)
            {
                UnityEngine.Object.Destroy(rateText.gameObject);
            }

            Transform parent = source.transform.parent;
            if (parent == null)
            {
                rateText = null;
                sourceText = null;
                return;
            }

            GameObject clone = UnityEngine.Object.Instantiate(source.gameObject, parent);
            clone.name = "TempRateIndicator";

            rateText = clone.GetComponent<TextMeshProUGUI>();
            sourceText = source;

            if (rateText == null)
            {
                UnityEngine.Object.Destroy(clone);
                return;
            }

            rateText.raycastTarget = false;
            rateText.enableWordWrapping = false;
            rateText.overflowMode = TextOverflowModes.Overflow;
            rateText.fontSize = Mathf.Max(8f, source.fontSize * 0.65f);
            rateText.alignment = TextAlignmentOptions.Center;

            RectTransform src = source.rectTransform;
            RectTransform dst = rateText.rectTransform;

            dst.SetParent(src, false);
            // Прямо под температурой, по центру.
            dst.anchorMin = new Vector2(0.5f, 0f);
            dst.anchorMax = new Vector2(0.5f, 0f);
            dst.pivot = new Vector2(0.5f, 1f);
            dst.anchoredPosition = new Vector2(0f, -4f);
            dst.sizeDelta = new Vector2(Mathf.Max(src.rect.width, 120f), src.rect.height);
            dst.localScale = Vector3.one;
            dst.localRotation = Quaternion.identity;

            rateText.text = "0.00°/с";
            rateText.color = view.normalTextColor;
        }
    }
}
