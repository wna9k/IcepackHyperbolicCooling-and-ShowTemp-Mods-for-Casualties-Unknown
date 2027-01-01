using System;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using System.Collections.Generic;

namespace IcepackHyperbolicCooling
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public class Plugin : BaseUnityPlugin
    {
        public const string PluginGuid = "com.multitool.icepack.hyperboliccooling";
        public const string PluginName = "Icepack Hyperbolic Cooling";
        public const string PluginVersion = "1.5.0";

        // Длительность эффекта ChilledLimb (снежинка на теле) в оригинальной игре.
        internal const float EffectDuration = 150f;

        internal static ConfigEntry<float> TotalCooling;
        internal static ConfigEntry<float> ShapeSeconds;
        internal static ConfigEntry<float> RechargeDurationMultiplier;

        // Ванильная скорость перезарядки icepack: rotSpeed = -0.9 => +0.9% condition в секунду.
        private const float BaseIcepackRechargePerSecond = 0.009f;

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
                $"hyperbola shape={ShapeSeconds.Value}s, recharge duration x{RechargeDurationMultiplier.Value}.");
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
                // применение суммарно давало ровно TotalDegrees градусов.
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
}
