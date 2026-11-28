using System;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using MegaCrit.Sts2.Core.ControllerInput;
using MegaCrit.Sts2.Core.ControllerInput.ControllerConfigs;

namespace Switch2Compat;

internal static class Switch2ControllerLayout
{
    private const ControllerMappingType Switch2MappingType = (ControllerMappingType)0x535332;

    internal static void Initialize()
    {
        MethodInfo defaultMap = typeof(ControllerConfig).GetMethod("get_DefaultControllerInputMap",
            BindingFlags.Public | BindingFlags.Instance)!;
        MethodInfo defaultMapTarget = typeof(Switch2ControllerLayout).GetMethod(nameof(GetDefaultControllerInputMap),
            BindingFlags.NonPublic | BindingFlags.Static)!;
        Bootstrap.Redirect(defaultMap, defaultMapTarget);

        MethodInfo mappingType = typeof(SwitchConfig).GetMethod("get_ControllerMappingType",
            BindingFlags.Public | BindingFlags.Instance)!;
        MethodInfo mappingTypeTarget = typeof(Switch2ControllerLayout).GetMethod(nameof(GetMappingType),
            BindingFlags.NonPublic | BindingFlags.Static)!;
        Bootstrap.Redirect(mappingType, mappingTypeTarget);
        Console.WriteLine("STS2 COMPAT: Nintendo controller layout defaults enabled");
    }

    private static ControllerMappingType GetMappingType(SwitchConfig config)
    {
        return Switch2MappingType;
    }

    private static Dictionary<StringName, StringName> GetDefaultControllerInputMap(ControllerConfig config)
    {
        bool nintendo = config is SwitchConfig;
        return new Dictionary<StringName, StringName>
        {
            { MegaInput.confirm, nintendo ? Controller.faceButtonWest : Controller.faceButtonNorth },
            { MegaInput.endTurn, nintendo ? Controller.faceButtonWest : Controller.faceButtonNorth },
            { MegaInput.cancel, nintendo ? Controller.faceButtonSouth : Controller.faceButtonEast },
            { MegaInput.select, nintendo ? Controller.faceButtonEast : Controller.faceButtonSouth },
            { MegaInput.viewExhaustPileAndTabRight, Controller.rightBumper },
            { MegaInput.viewDeckAndTabLeft, Controller.leftBumper },
            { MegaInput.topPanel, nintendo ? Controller.faceButtonNorth : Controller.faceButtonWest },
            { MegaInput.viewDrawPile, Controller.leftTrigger },
            { MegaInput.viewDiscardPile, Controller.rightTrigger },
            { MegaInput.viewMap, Controller.selectButton },
            { MegaInput.peek, Controller.lStickPress },
            { MegaInput.up, Controller.dPadUp },
            { MegaInput.down, Controller.dPadDown },
            { MegaInput.left, Controller.dPadLeft },
            { MegaInput.right, Controller.dPadRight },
            { MegaInput.altUp, Controller.rStickUp },
            { MegaInput.altDown, Controller.rStickDown },
            { MegaInput.altLeft, Controller.rStickLeft },
            { MegaInput.altRight, Controller.rStickRight },
            { MegaInput.pauseAndBack, Controller.startButton },
        };
    }
}
