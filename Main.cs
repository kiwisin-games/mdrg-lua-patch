#nullable disable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

using HarmonyLib;
using MelonLoader;
using UnityEngine;

using Il2CppInterop.Runtime;
using Il2CppMoonSharp.Interpreter;
using Il2CppMoonSharp.VsCodeDebugger;

using ManagedActionString = System.Action<string>;
using Il2CppActionString = Il2CppSystem.Action<string>;


namespace MeuMod
{
  public class Main : MelonMod
  {
    public override void OnInitializeMelon()
    {
      ShutdownState.Reset();

      LuaPatchConfig.Initialize();
      GamePaths.Initialize();
      LuaHotReloadWatcher.Initialize();

      MelonLogger.Msg("LuaPatch Loaded!");
      MelonLogger.Msg($"[LuaPatch] GameRoot: {GamePaths.GameRoot}");
      MelonLogger.Msg($"[LuaPatch] LuaDumps: {GamePaths.LuaDumpsDir}");
      MelonLogger.Msg($"[LuaPatch] LuaExec: {GamePaths.LuaExecDir}");
      MelonLogger.Msg($"[LuaPatch] LuaReload: {GamePaths.LuaReloadDir}");

      LuaExecutor.EnsureDefaultFiles();

      if (LuaPatchConfig.EnablePrintRedirect.Value)
        LuaPrintRedirect.InstallDefaultOptions();

      if (LuaPatchConfig.EnableDebugger.Value)
        MoonSharpDebuggerBridge.Start();
    }

    public override void OnUpdate()
    {
      if (ShutdownState.IsShuttingDown)
        return;

      if (!LuaPatchConfig.EnableLuaExec.Value)
        return;

      if (Input.GetKeyDown(KeyCode.F6))
        LuaExecutor.ExecuteDefaultFile();

      if (Input.GetKeyDown(KeyCode.F7))
        LuaExecutor.ExecuteReloadFile();

      if (Input.GetKeyDown(KeyCode.F8))
        LuaHotReloadWatcher.Toggle();

      LuaHotReloadWatcher.Update();
    }

    public override void OnApplicationQuit()
    {
      Shutdown("OnApplicationQuit");
    }

    private static void Shutdown(string source)
    {
      if (!ShutdownState.Begin(source))
        return;

      ShutdownWatchdog.Start();

      MelonLogger.Msg($"[LuaPatch] Shutdown started: {source}");

      LuaHotReloadWatcher.Shutdown();
      LuaIoBridge.Shutdown();
      MoonSharpDebuggerBridge.Stop();
      LuaPrintRedirect.ClearForShutdown();

      MelonLogger.Msg("[LuaPatch] Shutdown finished.");
    }
  }
}
