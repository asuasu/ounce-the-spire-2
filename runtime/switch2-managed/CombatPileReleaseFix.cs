using System;
using System.Reflection;
using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.Capstones;
using MegaCrit.Sts2.Core.Nodes.Vfx;

namespace Switch2Compat;

// NCombatPilesContainer.Enable() enables the exhaust pile button even when the pile is empty,
// so its hotkey (R) reaches NCombatCardPile.OnRelease's empty-pile branch. NExhaustPileButton
// never sets _emptyPileMessage, and the branch dereferences it. On desktop the resulting
// NullReferenceException is logged and the press does nothing; here a managed null dereference
// is a fatal data abort. This copy of OnRelease skips the thought bubble when there is no
// message, which matches the desktop outcome.
internal static class CombatPileReleaseFix
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private static FieldInfo bumpTween = null!;
    private static FieldInfo icon = null!;
    private static FieldInfo pile = null!;
    private static FieldInfo localPlayer = null!;
    private static FieldInfo emptyPileMessage = null!;
    private static PropertyInfo isFocused = null!;
    private static PropertyInfo hotkeys = null!;
    private static Vector2 hoverScale;
    private static bool reported;

    internal static void Initialize()
    {
        Type type = typeof(NCombatCardPile);
        bumpTween = Field(type, "_bumpTween");
        icon = Field(type, "_icon");
        pile = Field(type, "_pile");
        localPlayer = Field(type, "_localPlayer");
        emptyPileMessage = Field(type, "_emptyPileMessage");
        hoverScale = (Vector2)Field(type, "_hoverScale", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null)!;
        isFocused = type.GetProperty("IsFocused", Instance)
            ?? throw new MissingMemberException(type.FullName, "IsFocused");
        hotkeys = type.GetProperty("Hotkeys", Instance)
            ?? throw new MissingMemberException(type.FullName, "Hotkeys");

        MethodInfo source = type.GetMethod("OnRelease", Instance, Type.EmptyTypes)
            ?? throw new MissingMethodException(type.FullName, "OnRelease");
        MethodInfo target = typeof(CombatPileReleaseFix).GetMethod(nameof(OnRelease),
            BindingFlags.NonPublic | BindingFlags.Static)!;
        Bootstrap.Redirect(source, target);
        Console.WriteLine("STS2 COMPAT: empty combat pile release guarded");
    }

    private static FieldInfo Field(Type type, string name, BindingFlags flags = Instance)
    {
        return type.GetField(name, flags) ?? throw new MissingFieldException(type.FullName, name);
    }

    // Same as NCombatCardPile.OnRelease, except for the null check on _emptyPileMessage.
    private static void OnRelease(NCombatCardPile self)
    {
        ((Tween?)bumpTween.GetValue(self))?.Kill();
        Tween tween = self.CreateTween();
        bumpTween.SetValue(self, tween);
        var iconNode = (Control)icon.GetValue(self)!;
        tween.TweenProperty(iconNode, "scale", (bool)isFocused.GetValue(self)! ? hoverScale : Vector2.One, 0.05);
        tween.TweenProperty(iconNode, "modulate", Colors.White, 0.5)
            .SetEase(Tween.EaseType.Out).SetTrans(Tween.TransitionType.Expo);

        var cardPile = (CardPile?)pile.GetValue(self);
        var player = (Player?)localPlayer.GetValue(self);
        if (cardPile == null || player == null || !CombatManager.Instance.IsInProgress)
            return;
        if (NTargetManager.Instance.IsInSelection)
            NTargetManager.Instance.CancelTargeting();

        if (cardPile.IsEmpty)
        {
            NCapstoneContainer? container = NCapstoneContainer.Instance;
            if (container != null && container.InUse)
                container.Close();
            var message = (LocString?)emptyPileMessage.GetValue(self);
            if (message == null)
            {
                if (!reported)
                {
                    reported = true;
                    Console.WriteLine($"STS2 COMPAT: empty {cardPile.Type} pile has no message; release ignored");
                }
                return;
            }
            NThoughtBubbleVfx? child = NThoughtBubbleVfx.Create(message.GetFormattedText(), player.Creature, 2.0);
            NCombatRoom.Instance?.CombatVfxContainer.AddChildSafely(child);
        }
        else if (NCapstoneContainer.Instance?.CurrentCapstoneScreen is NCardPileScreen screen && screen.Pile == cardPile)
        {
            NCapstoneContainer.Instance.Close();
        }
        else
        {
            NCardPileScreen.ShowScreen(cardPile, (string[])hotkeys.GetValue(self)!);
        }
    }
}
