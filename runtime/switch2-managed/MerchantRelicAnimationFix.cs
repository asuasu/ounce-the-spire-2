using System;
using System.Reflection;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Audio.Debug;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Runs.History;
using MegaCrit.Sts2.Core.Saves;

namespace Switch2Compat;

internal static class MerchantRelicAnimationFix
{
    internal static void Initialize(Assembly gameAssembly)
    {
        MethodInfo source = gameAssembly.GetType("MegaCrit.Sts2.Core.Commands.RelicCmd", throwOnError: true)!
            .GetMethod("Obtain", BindingFlags.Public | BindingFlags.Static,
                new[] { typeof(RelicModel), typeof(Player), typeof(int) })!;
        MethodInfo target = typeof(MerchantRelicAnimationFix).GetMethod(nameof(Obtain),
            BindingFlags.NonPublic | BindingFlags.Static)!;
        Bootstrap.Redirect(source, target);
        Console.WriteLine("STS2 COMPAT: duplicate merchant relic animation disabled");
    }

    private static async Task<RelicModel> Obtain(RelicModel relic, Player player, int index = -1)
    {
        relic.AssertMutable();
        IRunState runState = player.RunState;
        runState.CurrentMapPointHistoryEntry?.GetEntry(player.NetId).RelicChoices.Add(
            new ModelChoiceHistoryEntry(relic.Id, wasPicked: true));
        player.AddRelicInternal(relic, index);
        if (!relic.IsStackable)
        {
            player.RelicGrabBag.Remove(relic);
            runState.SharedRelicGrabBag.Remove(relic);
        }
        if (LocalContext.IsMe(player))
        {
            if (runState.CurrentRoom is MerchantRoom)
            {
                Console.WriteLine($"STS2 COMPAT: merchant relic animation deduplicated id={relic.Id}");
            }
            else
            {
                NRun.Instance?.GlobalUi.RelicInventory.AnimateRelic(relic);
            }
            NDebugAudioManager.Instance?.Play("relic_get.mp3");
            SaveManager.Instance.MarkRelicAsSeen(relic);
        }
        relic.FloorAddedToDeck = runState.TotalFloor;
        await relic.AfterObtained();
        return relic;
    }
}
