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
  public static class ShutdownWatchdog
  {
    private static int _started;

    public static void Start()
    {
      try
      {
        if (LuaPatchConfig.ShutdownWatchdogEnabled != null && !LuaPatchConfig.ShutdownWatchdogEnabled.Value)
          return;
      }
      catch
      {
      }

      if (System.Threading.Interlocked.Exchange(ref _started, 1) != 0)
        return;

      int delayMs = 3000;

      try
      {
        if (LuaPatchConfig.ShutdownWatchdogDelayMs != null)
          delayMs = Math.Max(500, LuaPatchConfig.ShutdownWatchdogDelayMs.Value);
      }
      catch
      {
      }

      System.Threading.Thread thread = new System.Threading.Thread(() =>
      {
        try
        {
          System.Threading.Thread.Sleep(delayMs);

          if (!ShutdownState.IsShuttingDown)
            return;

          MelonLogger.Warning($"[LuaPatch] Shutdown watchdog forcing process exit after {delayMs}ms.");
          Environment.Exit(0);
        }
        catch
        {
        }
      });

      thread.IsBackground = true;
      thread.Name = "LuaPatch Shutdown Watchdog";
      thread.Start();
    }

    public static void Reset()
    {
      System.Threading.Volatile.Write(ref _started, 0);
    }
  }
}
