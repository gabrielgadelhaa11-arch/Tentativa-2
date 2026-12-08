using BepInEx;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using UnityEngine;

namespace SilentKiller;

// Mod para sala privada: o HOST (você) continua Tripulante, mas aperta Q e mata o jogador mais próximo.
// - Cooldown de 15s
// - Você NÃO vira impostor: não vê outros impostores e, se for ejetado, aparece "não era impostor".
// - Precisa ser host, porque quem manda o kill pra todo mundo é o host.
[BepInPlugin("com.seucanal.silentkiller", "SilentKiller", "1.0.0")]
[BepInProcess("Among Us.exe")]
public class Plugin : BasePlugin
{
    public const KeyCode KillKey = KeyCode.Q;
    public const float Cooldown = 15f;
    public const float KillRange = 1.8f; // igual ao "Médio" do Among Us

    public static float Timer = Cooldown;
    public static bool ReadyNotified;

    public override void Load()
    {
        new Harmony("com.seucanal.silentkiller").PatchAll();
        Log.LogInfo("SilentKiller carregado.");
    }
}

[HarmonyPatch(typeof(HudManager), nameof(HudManager.Update))]
public static class HudUpdatePatch
{
    public static void Postfix(HudManager __instance)
    {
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
            return;
        }

        if (Plugin.Timer > 0f)
        {
            Plugin.Timer -= Time.deltaTime;
            if (Plugin.Timer <= 0f && !Plugin.ReadyNotified)
            {
                Plugin.ReadyNotified = true;
                Notify(__instance, "Kill pronto! (Q)");
            }
        }

        if (!Input.GetKeyDown(Plugin.KillKey)) return;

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

        var target = FindClosest(me);
        if (target == null) return;

        // Como somos o host, o servidor local aceita e replica o kill para todos.
        me.RpcMurderPlayer(target, true);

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
