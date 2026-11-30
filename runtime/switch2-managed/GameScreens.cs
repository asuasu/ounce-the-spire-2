using System;
using System.Reflection;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Screens.Capstones;

namespace Switch2Compat;

// The game's current root scene (main menu, run), room inside a run and capstone screen
// (deck view, card pile, ...). Main thread only.
internal static class GameScreens
{
    private static readonly FieldInfo? RoomContainerField =
        typeof(NRun).GetField("_roomContainer", BindingFlags.Instance | BindingFlags.NonPublic);

    internal static bool RoomsAvailable => RoomContainerField != null;

    internal static void Current(out object? root, out object? room, out object? screen)
    {
        root = NGame.Instance?.RootSceneContainer?.CurrentScene;
        NRun? run = root as NRun;
        room = null;
        if (run != null && RoomContainerField?.GetValue(run) is NSceneContainer rooms)
            room = rooms.CurrentScene;
        screen = run != null ? NCapstoneContainer.Instance?.CurrentCapstoneScreen : null;
    }

    internal static string Name(object? value) => value?.GetType().Name ?? "-";
}
