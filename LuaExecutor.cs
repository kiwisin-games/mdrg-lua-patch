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
  public static class LuaExecutor
  {
    private const string ExecFileName = "exec.lua";
    private const string ReloadFileName = "reload.lua";

    public static void EnsureDefaultFiles()
    {
      EnsureFile(
        GetExecPath(ExecFileName),
        "print('[LuaExec] running exec.lua')\n" +
        "print('[LuaExec] edit UserData/LuaExec/exec.lua and press F6 in-game')\n" +
        "_G.__MDRG_EXEC_COUNT = (_G.__MDRG_EXEC_COUNT or 0) + 1\n" +
        "print('[LuaExec] count:', _G.__MDRG_EXEC_COUNT)\n"
      );

      EnsureFile(
        GetExecPath(ReloadFileName),
        "print('[LuaReload] running reload.lua')\n" +
        "_G.__MDRG_RELOAD_COUNT = (_G.__MDRG_RELOAD_COUNT or 0) + 1\n" +
        "print('[LuaReload] count:', _G.__MDRG_RELOAD_COUNT)\n"
      );

      EnsureFile(
        Path.Combine(GamePaths.LuaReloadDir, "example.lua"),
        "print('[LuaHotReload] example.lua changed/reloaded')\n" +
        "_G.__MDRG_AUTO_RELOAD_COUNT = (_G.__MDRG_AUTO_RELOAD_COUNT or 0) + 1\n" +
        "print('[LuaHotReload] count:', _G.__MDRG_AUTO_RELOAD_COUNT)\n"
      );
    }

    private static void EnsureFile(string path, string content)
    {
      try
      {
        Directory.CreateDirectory(Path.GetDirectoryName(path));

        if (File.Exists(path))
          return;

        File.WriteAllText(path, content, Encoding.UTF8);
      }
      catch (Exception ex)
      {
        MelonLogger.Warning($"[LuaExec] Failed to create default file: {path}");
        MelonLogger.Warning(ex.ToString());
      }
    }

    public static void ExecuteDefaultFile()
    {
      ExecuteFile(ExecFileName);
    }

    public static void ExecuteReloadFile()
    {
      ExecuteFile(ReloadFileName);
    }

    public static void ExecuteFile(string relativePath)
    {
      if (ShutdownState.IsShuttingDown)
        return;

      if (string.IsNullOrWhiteSpace(relativePath))
      {
        MelonLogger.Warning("[LuaExec] Empty relative path.");
        return;
      }

      string path = GetExecPath(relativePath);
      ExecutePath(path);
    }

    public static void ExecutePath(string path)
    {
      if (ShutdownState.IsShuttingDown)
        return;

      Script script = MoonSharpDebuggerBridge.LastScript;

      if (script == null)
      {
        MelonLogger.Warning("[LuaExec] No MoonSharp Script captured yet.");
        return;
      }

      ExecutePath(script, path);
    }

    public static void ExecutePath(Script script, string path)
    {
      if (ShutdownState.IsShuttingDown)
        return;

      if (script == null)
      {
        MelonLogger.Warning("[LuaExec] Script is null.");
        return;
      }

      if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
      {
        MelonLogger.Warning($"[LuaExec] File not found: {path}");
        return;
      }

      try
      {
        string fullPath = Path.GetFullPath(path);
        string code = File.ReadAllText(fullPath, Encoding.UTF8);
        string friendlyName = fullPath;

        MoonSharpDebuggerBridge.Attach(script, friendlyName);
        LuaPrintRedirect.Install(script, friendlyName);

        if (LuaPatchConfig.EnableSafeIoBridge.Value)
          LuaIoBridge.Install(script);

        MelonLogger.Msg($"[LuaExec] Executing: {fullPath}");

        InvokeDoString(script, code, friendlyName);

        MelonLogger.Msg($"[LuaExec] Done: {fullPath}");
      }
      catch (Exception ex)
      {
        MelonLogger.Error($"[LuaExec] Failed to execute: {path}");
        MelonLogger.Error(ex);
      }
    }

    private static string GetExecPath(string relativePath)
    {
      string normalized = relativePath.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
      return Path.Combine(GamePaths.LuaExecDir, normalized);
    }

    private static void InvokeDoString(Script script, string code, string friendlyName)
    {
      Type scriptType = typeof(Script);

      MethodInfo doString = scriptType.GetMethod(
        "DoString",
        new[] { typeof(string), typeof(Table), typeof(string) }
      );

      if (doString != null)
      {
        doString.Invoke(script, new object[] { code, null, friendlyName });
        return;
      }

      MethodInfo loadString = scriptType.GetMethod(
        "LoadString",
        new[] { typeof(string), typeof(Table), typeof(string) }
      );

      if (loadString == null)
        throw new MissingMethodException("Script.LoadString(string, Table, string) not found.");

      object dynValue = loadString.Invoke(script, new object[] { code, null, friendlyName });

      MethodInfo call = scriptType
        .GetMethods(BindingFlags.Instance | BindingFlags.Public)
        .FirstOrDefault(m => m.Name == "Call" && m.GetParameters().Length == 1);

      if (call == null)
        throw new MissingMethodException("Script.Call(DynValue) not found.");

      call.Invoke(script, new[] { dynValue });
    }
  }
}
