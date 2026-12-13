using System;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Ftue;

namespace Switch2Compat;

// Keeps a first-time tutorial popup (NFtue, such as the ascension one shown when the
// character-select lobby opens after the first ascension unlock) in charge of controller input
// until it is confirmed. The game relies on two things for that:
//  - NHotkeyManager runs only the last handler pushed for an input. NFtue pushes an empty
//    "blocking" handler for every input when it enters the tree, and its confirm button pushes
//    its own after that. A button underneath that gets enabled later pushes its handler after
//    both and takes the input: on the console, A started the run under the popup, and the
//    popup could not be confirmed at all.
//  - Focus stays on the popup. A focused button underneath takes ui_select in its own
//    _GuiInput before any hotkey is looked at.
// Each frame while an NFtue is the open modal: handlers that nodes outside it pushed after its
// blocking handler move to just before it (their order among themselves is kept, so the screen
// underneath behaves as before once the popup closes), and focus that left the popup goes back
// to its confirm button.
internal static class FtueInputGuard
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;

    private static FieldInfo? pressedField, releasedField, blockingField;
    private static bool broken;
    private static NFtue? guarded;
    private static Control? confirm;
    private static readonly List<Action> Moved = new();

    // From TransitionGc.Attach, once Godot APIs work.
    internal static void Initialize()
    {
        Type manager = typeof(NHotkeyManager);
        pressedField = manager.GetField("_hotkeyPressedBindings", Instance);
        releasedField = manager.GetField("_hotkeyReleasedBindings", Instance);
        blockingField = manager.GetField("_blockingScreens", Instance);
        if (pressedField == null || releasedField == null || blockingField == null)
        {
            broken = true;
            Console.Error.WriteLine("STS2 COMPAT: NHotkeyManager layout differs; tutorial popups not guarded");
        }
    }

    // Main thread, every frame.
    internal static void Update()
    {
        if (broken)
            return;
        try
        {
            if (NModalContainer.Instance?.OpenModal is not NFtue ftue || !GodotObject.IsInstanceValid(ftue) || !ftue.IsInsideTree())
            {
                guarded = null;
                confirm = null;
                return;
            }
            if (!ReferenceEquals(ftue, guarded))
            {
                guarded = ftue;
                confirm = FindConfirm(ftue);
            }
            KeepHotkeys(ftue);
            KeepFocus(ftue);
        }
        catch (Exception ex)
        {
            broken = true;
            Console.Error.WriteLine($"STS2 COMPAT: tutorial popup guard stopped: {ex.Message}");
        }
    }

    private static Control? FindConfirm(Node node)
    {
        foreach (Node child in node.GetChildren())
        {
            if (child is NFtueConfirmButton button)
                return button;
            if (FindConfirm(child) is { } found)
                return found;
        }
        return null;
    }

    private static bool Inside(NFtue ftue, Node node) => node == ftue || ftue.IsAncestorOf(node);

    private static void KeepHotkeys(NFtue ftue)
    {
        NHotkeyManager? manager = NHotkeyManager.Instance;
        if (manager == null)
            return;
        var blocking = (Dictionary<Node, Action>)blockingField!.GetValue(manager)!;
        if (!blocking.TryGetValue(ftue, out Action? block))
            return;
        Reorder((Dictionary<StringName, List<Action>>)pressedField!.GetValue(manager)!, ftue, block);
        Reorder((Dictionary<StringName, List<Action>>)releasedField!.GetValue(manager)!, ftue, block);
    }

    private static void Reorder(Dictionary<StringName, List<Action>> bindings, NFtue ftue, Action block)
    {
        foreach (List<Action> list in bindings.Values)
        {
            int index = list.IndexOf(block);
            if (index < 0)
                continue;
            Moved.Clear();
            for (int i = index + 1; i < list.Count; i++)
            {
                if (list[i].Target is Node node && GodotObject.IsInstanceValid(node) && !Inside(ftue, node))
                {
                    Moved.Add(list[i]);
                    list.RemoveAt(i);
                    i--;
                }
            }
            if (Moved.Count > 0)
                list.InsertRange(index, Moved);
        }
        Moved.Clear();
    }

    private static void KeepFocus(NFtue ftue)
    {
        Control? owner = ftue.GetViewport()?.GuiGetFocusOwner();
        if (owner == null || Inside(ftue, owner))
            return;
        Control target = confirm != null && GodotObject.IsInstanceValid(confirm) && confirm.IsVisibleInTree() ? confirm : ftue;
        target.GrabFocus();
    }
}
