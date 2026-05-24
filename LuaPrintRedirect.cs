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
  public static class LuaPrintRedirect
  {
    private sealed class HandlerPair
    {
      public string Label;
      public ManagedActionString Managed;
      public Il2CppActionString Il2Cpp;
    }

    private static readonly Dictionary<IntPtr, HandlerPair> PrintHandlers =
      new Dictionary<IntPtr, HandlerPair>();

    private static readonly Dictionary<IntPtr, WeakReference<Script>> InstalledScripts =
      new Dictionary<IntPtr, WeakReference<Script>>();

    private static readonly Dictionary<IntPtr, Il2CppActionString> OriginalScriptDebugPrint =
      new Dictionary<IntPtr, Il2CppActionString>();

    private static HandlerPair DefaultHandler;
    private static bool HasOriginalDefaultDebugPrint;
    private static Il2CppActionString OriginalDefaultDebugPrint;

    public static void InstallDefaultOptions()
    {
      if (ShutdownState.IsShuttingDown)
        return;

      try
      {
        if (DefaultHandler == null)
          DefaultHandler = CreateHandler("Default");

        if (Script.DefaultOptions != null)
        {
          if (!HasOriginalDefaultDebugPrint)
          {
            OriginalDefaultDebugPrint = Script.DefaultOptions.DebugPrint;
            HasOriginalDefaultDebugPrint = true;
          }

          Script.DefaultOptions.DebugPrint = DefaultHandler.Il2Cpp;
          MelonLogger.Msg("[Lua-Print] DefaultOptions.DebugPrint redirected.");
        }
      }
      catch (Exception ex)
      {
        MelonLogger.Warning("[Lua-Print] Failed to redirect DefaultOptions.DebugPrint:");
        MelonLogger.Warning(ex.ToString());
      }
    }

    public static void Install(Script script, string sourceHint)
    {
      if (ShutdownState.IsShuttingDown)
        return;

      if (script == null)
        return;

      try
      {
        IntPtr ptr = MoonSharpDebuggerBridge.GetScriptPointer(script);

        if (ptr == IntPtr.Zero)
          return;

        if (!PrintHandlers.TryGetValue(ptr, out HandlerPair pair))
        {
          pair = CreateHandler(CreateLabel(script, sourceHint));
          PrintHandlers[ptr] = pair;
        }
        else
        {
          string label = CreateLabel(script, sourceHint);

          if (!string.IsNullOrWhiteSpace(label))
            pair.Label = label;
        }

        if (script.Options != null)
        {
          if (!OriginalScriptDebugPrint.ContainsKey(ptr))
            OriginalScriptDebugPrint[ptr] = script.Options.DebugPrint;

          InstalledScripts[ptr] = new WeakReference<Script>(script);
          script.Options.DebugPrint = pair.Il2Cpp;
        }
      }
      catch (Exception ex)
      {
        MelonLogger.Warning("[Lua-Print] Failed to install print redirect:");
        MelonLogger.Warning(ex.ToString());
      }
    }

    public static void Clear()
    {
      RestoreScriptDebugPrint();
      RestoreDefaultDebugPrint();
      ClearManagedState();
    }

    public static void ClearForShutdown()
    {
      // During Unity/Il2Cpp teardown, touching old Script instances can hang.
      // For process shutdown, clearing managed references is safer than restoring every script option.
      ClearManagedState();
    }

    private static void ClearManagedState()
    {
      PrintHandlers.Clear();
      InstalledScripts.Clear();
      OriginalScriptDebugPrint.Clear();
      DefaultHandler = null;
      OriginalDefaultDebugPrint = null;
      HasOriginalDefaultDebugPrint = false;
    }

    private static void RestoreDefaultDebugPrint()
    {
      try
      {
        if (Script.DefaultOptions != null && HasOriginalDefaultDebugPrint)
          Script.DefaultOptions.DebugPrint = OriginalDefaultDebugPrint;
      }
      catch (Exception ex)
      {
        MelonLogger.Warning("[Lua-Print] Failed to restore DefaultOptions.DebugPrint:");
        MelonLogger.Warning(ex.ToString());
      }
    }

    private static void RestoreScriptDebugPrint()
    {
      foreach (KeyValuePair<IntPtr, WeakReference<Script>> entry in InstalledScripts)
      {
        try
        {
          if (!entry.Value.TryGetTarget(out Script script))
            continue;

          if (script == null || script.Options == null)
            continue;

          if (OriginalScriptDebugPrint.TryGetValue(entry.Key, out Il2CppActionString originalDebugPrint))
            script.Options.DebugPrint = originalDebugPrint;
          else
            script.Options.DebugPrint = null;
        }
        catch (Exception ex)
        {
          MelonLogger.Warning("[Lua-Print] Failed to restore script DebugPrint:");
          MelonLogger.Warning(ex.ToString());
        }
      }
    }

    private static HandlerPair CreateHandler(string label)
    {
      HandlerPair pair = new HandlerPair();
      pair.Label = string.IsNullOrWhiteSpace(label) ? "Lua" : label;
      pair.Managed = message => OnLuaPrint(pair.Label, message);
      pair.Il2Cpp = DelegateSupport.ConvertDelegate<Il2CppActionString>(pair.Managed);
      return pair;
    }

    private static string CreateLabel(Script script, string sourceHint)
    {
      string label = sourceHint;

      if (string.IsNullOrWhiteSpace(label))
        label = script.GetHashCode().ToString("X");

      try
      {
        if (Path.IsPathRooted(label))
          label = Path.GetFileName(label);
      }
      catch
      {
      }

      label = LuaDumper.MakeSafeFileName(label);

      if (label.Length > 64)
        label = label.Substring(0, 64);

      return label;
    }

    private static void OnLuaPrint(string scriptLabel, string message)
    {
      if (ShutdownState.IsShuttingDown)
        return;

      if (message == null)
        message = "nil";

      MelonLogger.Msg($"[Lua:{scriptLabel}] {message}");
    }
  }
}
