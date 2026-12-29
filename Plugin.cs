using System;
using System.Collections.Generic;
using System.Globalization;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace IcepackHyperbolicCooling
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public class Plugin : BaseUnityPlugin
    {
        public const string PluginGuid = "com.multitool.icepack.hyperboliccooling";
        public const string PluginName = "Icepack Hyperbolic Cooling";
        public const string PluginVersion = "1.4.0";

        // Длительность эффекта ChilledLimb (снежинка на теле) в оригинальной игре.
        internal const float EffectDuration = 150f;

        internal static ConfigEntry<float> TotalCooling;
        internal static ConfigEntry<float> ShapeSeconds;
        internal static ConfigEntry<float> RateColorThreshold;
        internal static ConfigEntry<float> RechargeDurationMultiplier;

        // Ванильная скорость перезарядки icepack: rotSpeed = -0.9 => +0.9% condition в секунду.
        private const float BaseIcepackRechargePerSecond = 0.009f;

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
            TotalCooling = Config.Bind(
                "Cooling",
                "TotalDegrees",
                2f,
                "Суммарное снижение температуры тела (в градусах) за всё время действия одного охлаждающего пакета.");

            ShapeSeconds = Config.Bind(
                "Cooling",
                "HyperbolaShapeSeconds",
                15f,
                "Параметр формы гиперболы (в секундах): скорость охлаждения r(t) = C / (t + ShapeSeconds). " +
                "Меньше - резче охлаждение в начале; больше - плавнее.");

            RateColorThreshold = Config.Bind(
                "Indicator",
                "ColorThresholdDegPerSec",
                0.1f,
                "Порог цвета индикатора (°/с). В пределах ±порога индикатор белый, " +
                "быстрее охлаждение - синий, быстрее нагрев - красный.");

            RechargeDurationMultiplier = Config.Bind(
                "Cooling",
                "RechargeDurationMultiplier",
                1.15f,
                "Во сколько раз дольше длится перезарядка компресса по сравнению с ванильной (1.0 = как в оригинале, " +
                "1.15 = на 15% дольше). Перезарядка начинается сразу, как только condition < 100%.");

            var harmony = new Harmony(PluginGuid);
            harmony.PatchAll(typeof(Plugin).Assembly);

            Logger.LogInfo(
                $"{PluginName} v{PluginVersion} loaded. Total={TotalCooling.Value} C over {EffectDuration}s, " +
                $"hyperbola shape={ShapeSeconds.Value}s, indicator threshold={RateColorThreshold.Value} deg/s, " +
                $"recharge duration x{RechargeDurationMultiplier.Value}.");
        }

        /// <summary>
        /// Накопленное охлаждение (в градусах) к моменту elapsed от начала действия пакета.
        /// Интеграл гиперболической скорости r(t) = C / (t + tau) на отрезке [0, elapsed],
        /// нормированный так, чтобы к моменту duration суммарно снялось ровно TotalDegrees.
        /// </summary>
        internal static float CumulativeCooling(float elapsed, float duration)
        {
            if (elapsed <= 0f || duration <= 0f)
            {
                return 0f;
            }

            float total = Mathf.Max(0f, TotalCooling.Value);
            float tau = Mathf.Max(0.001f, ShapeSeconds.Value);

            if (elapsed >= duration)
            {
                return total;
            }

            float t = Mathf.Clamp(elapsed, 0f, duration);
            return total * Mathf.Log(1f + t / tau) / Mathf.Log(1f + duration / tau);
        }

        private void Update()
        {
            UpdateTemperatureRate();
            UpdateIcepackRecharge();
        }

        private void UpdateIcepackRecharge()
        {
            if (WorldGeneration.world == null || !WorldGeneration.world.worldExists)
            {
                return;
            }

            float dt = Time.deltaTime;
            if (dt <= 0f)
            {
                return;
            }

            float multiplier = Mathf.Max(0.01f, RechargeDurationMultiplier.Value);
            float rechargePerSecond = BaseIcepackRechargePerSecond / multiplier;

            List<Item> items = Item.allItems;
            if (items == null)
            {
                return;
            }

            for (int i = items.Count - 1; i >= 0; i--)
            {
                Item item = items[i];
                if (item == null || item.id != "icepack")
                {
                    continue;
                }

                if (item.condition < 1f)
                {
                    item.condition = Mathf.Min(1f, item.condition + rechargePerSecond * dt);
                }
            }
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
    /// После Item.SetupItems() подменяем действие охлаждающего пакета:
    /// убираем мгновенное -1°C и запускаем гиперболическое охлаждение через ChilledLimb.
    /// </summary>
    [HarmonyPatch(typeof(Item), "SetupItems")]
    internal static class SetupItemsPatch
    {
        [HarmonyPostfix]
        private static void Postfix()
        {
            if (Item.GlobalItems == null || !Item.GlobalItems.TryGetValue("icepack", out ItemInfo info))
            {
                return;
            }

            info.useLimbAction = ApplyIcepack;
            // Перезарядку компресса ведёт сам мод (Plugin.UpdateIcepackRecharge),
            // чтобы она гарантированно шла сразу после использования с нужной скоростью.
            info.rotSpeed = 0f;
        }

        private static void ApplyIcepack(Limb limb, Item item)
        {
            if (limb == null || limb.body == null || item == null)
            {
                return;
            }

            if (item.condition < 0.5f)
            {
                return;
            }

            item.condition -= 0.5f;

            ChilledLimb chilled = limb.gameObject.GetComponent<ChilledLimb>();
            if (chilled == null)
            {
                chilled = limb.gameObject.AddComponent<ChilledLimb>();
            }
            else if (chilled.timeLeft > 0f && chilled.maxTime > 0f)
            {
                // Если пакет кладут повторно, пока прошлый ещё действует,
                // досчитываем оставшуюся часть прошлого охлаждения, чтобы каждое
                // применение суммарно давало ровно 3 градуса.
                float elapsed = Mathf.Clamp(chilled.maxTime - chilled.timeLeft, 0f, chilled.maxTime);
                float delivered = Plugin.CumulativeCooling(elapsed, chilled.maxTime);
                float remaining = Mathf.Max(0f, Plugin.TotalCooling.Value - delivered);
                if (remaining > 0f)
                {
                    limb.body.temperature -= remaining;
                }
            }

            chilled.timeLeft = Plugin.EffectDuration;
            chilled.maxTime = Plugin.EffectDuration;
        }
    }

    /// <summary>
    /// Каждый кадр ChilledLimb.Update уменьшает timeLeft. Снимаем с тела разницу
    /// накопленного охлаждения между прежним и новым прошедшим временем.
    /// </summary>
    [HarmonyPatch(typeof(ChilledLimb), "Update")]
    internal static class ChilledLimbUpdatePatch
    {
        [HarmonyPrefix]
        private static void Prefix(ChilledLimb __instance, out float __state)
        {
            __state = __instance.timeLeft;
        }

        [HarmonyPostfix]
        private static void Postfix(ChilledLimb __instance, float __state)
        {
            float duration = __instance.maxTime;
            if (duration <= 0f || __state <= 0f)
            {
                return;
            }

            Limb limb = __instance.GetComponent<Limb>();
            if (limb == null || limb.body == null)
            {
                return;
            }

            float elapsedBefore = Mathf.Clamp(duration - __state, 0f, duration);
            float elapsedAfter = Mathf.Clamp(duration - __instance.timeLeft, 0f, duration);

            if (elapsedAfter <= elapsedBefore)
            {
                return;
            }

            float delta = Plugin.CumulativeCooling(elapsedAfter, duration)
                        - Plugin.CumulativeCooling(elapsedBefore, duration);

            if (delta > 0f)
            {
                limb.body.temperature -= delta;
            }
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
