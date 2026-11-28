using System;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Connection;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Game.PeerInput;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;

namespace Switch2Compat;

internal static class ContinueLoadingFix
{
    private static PropertyInfo? runStateProperty;
    private static MethodInfo? initializeShared;
    private static MethodInfo? initializeRunLobby;
    private static MethodInfo? initializeSavedRun;
    private static FieldInfo? runSaveManagerField;
    private static FieldInfo? forceSynchronousField;

    internal static void Initialize(Assembly gameAssembly)
    {
        const BindingFlags instance = BindingFlags.NonPublic | BindingFlags.Instance;
        Type runManagerType = gameAssembly.GetType("MegaCrit.Sts2.Core.Runs.RunManager", throwOnError: true)!;
        runStateProperty = runManagerType.GetProperty("State", instance)!;
        initializeShared = runManagerType.GetMethod("InitializeShared", instance)!;
        initializeRunLobby = runManagerType.GetMethod("InitializeRunLobby", instance)!;
        initializeSavedRun = runManagerType.GetMethod("InitializeSavedRun", instance)!;
        MethodInfo source = runManagerType.GetMethod("SetUpSavedSingleplayer", BindingFlags.Public | BindingFlags.Instance)!;
        MethodInfo target = typeof(ContinueLoadingFix).GetMethod(nameof(SetUpSavedSingleplayer),
            BindingFlags.NonPublic | BindingFlags.Static)!;
        Bootstrap.Redirect(source, target);

        Type saveManagerType = gameAssembly.GetType("MegaCrit.Sts2.Core.Saves.SaveManager", throwOnError: true)!;
        runSaveManagerField = saveManagerType.GetField("_runSaveManager", instance)!;
        Type runSaveManagerType = gameAssembly.GetType("MegaCrit.Sts2.Core.Saves.Managers.RunSaveManager", throwOnError: true)!;
        forceSynchronousField = runSaveManagerType.GetField("_forceSynchronous", instance)!;
    }

    private static async Task SetUpSavedSingleplayer(RunManager manager, RunState state, SerializableRun save)
    {
        if (runStateProperty!.GetValue(manager) != null)
            throw new InvalidOperationException("State is already set.");
        runStateProperty.SetValue(manager, state);

        object runSaveManager = runSaveManagerField!.GetValue(SaveManager.Instance)!;
        bool previousForceSynchronous = (bool)forceSynchronousField!.GetValue(runSaveManager)!;
        try
        {
            forceSynchronousField.SetValue(runSaveManager, true);
            await SaveManager.Instance.IncrementNumReloads(save, NetGameType.Singleplayer);
        }
        finally
        {
            forceSynchronousField.SetValue(runSaveManager, previousForceSynchronous);
        }

        var netGameService = new NetSingleplayerGameService();
        var inputSynchronizer = new PeerInputSynchronizer(netGameService);
        Invoke(initializeShared!, manager, netGameService, inputSynchronizer, true, save.DailyTime,
            save.StartTime, save.RunTime, save.WinTime, save.NumReloads);

        Type playerType = initializeRunLobby!.GetParameters()[2].ParameterType.GetGenericArguments()[0];
        object player = Activator.CreateInstance(playerType)!;
        SetMember(player, "id", netGameService.NetId);
        SetMember(player, "isModded", netGameService.LocalVersion.IsModded());
        Array players = Array.CreateInstance(playerType, 1);
        players.SetValue(player, 0);
        Invoke(initializeRunLobby, manager, netGameService, state, players);
        Invoke(initializeSavedRun!, manager, save);
    }

    private static void SetMember(object target, string name, object? value)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        Type type = target.GetType();
        FieldInfo? field = type.GetField(name, flags);
        if (field != null)
            field.SetValue(target, value);
        else
            type.GetProperty(name, flags)!.SetValue(target, value);
    }

    private static void Invoke(MethodInfo method, object target, params object?[] arguments)
    {
        try
        {
            method.Invoke(target, arguments);
        }
        catch (TargetInvocationException ex) when (ex.InnerException != null)
        {
            ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
        }
    }
}
