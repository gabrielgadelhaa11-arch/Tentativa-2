using System;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.Events;

namespace SilentKiller;

// Mod para sala privada: o HOST (você) continua Tripulante, mas ganha o BOTÃO DE KILL na tela
// (o mesmo botão vermelho do impostor, dá pra tocar no celular) e também a tecla Q no PC.
// - Cooldown de 15s
// - Você NÃO vira impostor: não vê outros impostores e, se for ejetado, aparece "não era impostor".
// - Precisa ser host, porque quem manda o kill pra todo mundo é o host.
[BepInPlugin("com.seucanal.silentkiller", "SilentKiller", "1.2.0")]
public class Plugin : BasePlugin
{
    public const KeyCode KillKey = KeyCode.Q;
    public const float Cooldown = 15f;
    public const float KillRange = 1.8f; // igual ao "Médio" do Among Us

    public static float Timer = Cooldown;
    public static bool ReadyNotified;
    public static bool ButtonHooked;
    public static bool ClickRequested;
    public static bool Disabled;

    public static BepInEx.Logging.ManualLogSource L;
    private static readonly HashSet<string> Seen = new HashSet<string>();

    // Escreve cada etapa só uma vez, para o log não encher. A última etapa que aparecer antes de um crash mostra onde caiu.
    public static void Step(string msg)
    {
        if (L != null && Seen.Add(msg)) L.LogInfo("[etapa] " + msg);
    }

    public override void Load()
    {
        L = Log;
        Log.LogInfo("SilentKiller 1.2.0 carregando...");
        new Harmony("com.seucanal.silentkiller").PatchAll();
        Log.LogInfo("SilentKiller carregado.");
    }
}

[HarmonyPatch(typeof(HudManager), nameof(HudManager.Update))]
public static class HudUpdatePatch
{
    public static void Postfix(HudManager __instance)
    {
        if (Plugin.Disabled) return;
        try
        {
            Run(__instance);
        }
        catch (Exception e)
        {
            Plugin.Disabled = true;
            Plugin.L.LogError("SilentKiller desligado por erro: " + e);
        }
    }

    private static void Run(HudManager __instance)
    {
        Plugin.Step("HudManager.Update chamado");
        var me = PlayerControl.LocalPlayer;
        var client = AmongUsClient.Instance;

        bool inRound = client != null
            && client.GameState == InnerNet.InnerNetClient.GameStates.Started
            && ShipStatus.Instance != null
            && me != null && me.Data != null && !me.Data.IsDead
            && MeetingHud.Instance == null
            && ExileController.Instance == null;

        // Fora da rodada: zera o cooldown (começa com 15s a cada rodada).
        if (!inRound)
        {
            Plugin.Timer = Plugin.Cooldown;
            Plugin.ReadyNotified = false;
            Plugin.ButtonHooked = false;
            Plugin.ClickRequested = false;
            return;
        }

        Plugin.Step("dentro da rodada");

        if (Plugin.Timer > 0f)
        {
            Plugin.Timer -= Time.deltaTime;
            if (Plugin.Timer <= 0f && !Plugin.ReadyNotified)
            {
                Plugin.ReadyNotified = true;
                Notify(__instance, "Kill pronto!");
            }
        }

        // Mostra o botão de kill (que o jogo esconde para Tripulante) e liga o cooldown nele.
        var kb = __instance.KillButton;
        if (kb != null)
        {
            Plugin.Step("achou KillButton");
            kb.gameObject.SetActive(true);
            kb.ToggleVisible(true);
            Plugin.Step("botao visivel");
            kb.SetCoolDown(Mathf.Max(Plugin.Timer, 0f), Plugin.Cooldown);
            Plugin.Step("cooldown do botao ok");

            if (!Plugin.ButtonHooked)
            {
                var pb = kb.GetComponent<PassiveButton>();
                Plugin.Step("PassiveButton obtido");
                if (pb != null)
                {
                    pb.OnClick.RemoveAllListeners();
                    Plugin.Step("listeners removidos");
                    pb.OnClick.AddListener(DelegateSupport.ConvertDelegate<UnityAction>(new Action(() => Plugin.ClickRequested = true)));
                    Plugin.ButtonHooked = true;
                    Plugin.Step("clique ligado");
                }
            }
        }

        bool pressed = Plugin.ClickRequested || Input.GetKeyDown(Plugin.KillKey);
        Plugin.ClickRequested = false;
        if (!pressed) return;

        if (!client.AmHost)
        {
            Notify(__instance, "Só o host pode usar o kill.");
            return;
        }

        if (Plugin.Timer > 0f)
        {
            Notify(__instance, $"Cooldown: {Mathf.CeilToInt(Plugin.Timer)}s");
            return;
        }

        Plugin.Step("procurando alvo");
        var target = FindClosest(me);
        if (target == null)
        {
            Notify(__instance, "Ninguém por perto.");
            return;
        }

        // Como somos o host, o servidor local aceita e replica o kill para todos.
        Plugin.Step("chamando RpcMurderPlayer");
        me.RpcMurderPlayer(target, true);
        Plugin.Step("RpcMurderPlayer ok");

        Plugin.Timer = Plugin.Cooldown;
        Plugin.ReadyNotified = false;
    }

    private static PlayerControl FindClosest(PlayerControl me)
    {
        PlayerControl best = null;
        float bestDist = Plugin.KillRange;
        var myPos = me.GetTruePosition();

        foreach (var p in PlayerControl.AllPlayerControls)
        {
            if (p == null || p.PlayerId == me.PlayerId) continue;
            if (p.Data == null || p.Data.IsDead || p.Data.Disconnected) continue;
            if (p.inVent || p.onLadder) continue;

            float d = Vector2.Distance(myPos, p.GetTruePosition());
            if (d <= bestDist)
            {
                bestDist = d;
                best = p;
            }
        }
        return best;
    }

    private static void Notify(HudManager hud, string msg)
    {
        try { hud.Notifier.AddDisconnectMessage(msg); }
        catch { }
    }
}
