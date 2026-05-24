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
  public static class LuaHotReloadWatcher
  {
    private static readonly Dictionary<string, DateTime> LastWriteTimes = new Dictionary<string, DateTime>();
    private static readonly Dictionary<string, DateTime> PendingReloads = new Dictionary<string, DateTime>();
    private static bool _runtimeEnabled;
    private static DateTime _nextScanTimeUtc;

    public static void Initialize()
    {
      _runtimeEnabled = LuaPatchConfig.EnableHotReloadWatcher.Value;
      Directory.CreateDirectory(GamePaths.LuaReloadDir);

      PrimeExistingFiles();

      MelonLogger.Msg($"[LuaHotReload] Auto reload enabled: {_runtimeEnabled}");
      MelonLogger.Msg($"[LuaHotReload] Watching: {GamePaths.LuaReloadDir}");
    }

    public static void Shutdown()
    {
      _runtimeEnabled = false;
      _nextScanTimeUtc = DateTime.MinValue;
      LastWriteTimes.Clear();
      PendingReloads.Clear();

      MelonLogger.Msg("[LuaHotReload] Shutdown complete.");
    }

    public static void Toggle()
    {
      if (ShutdownState.IsShuttingDown)
        return;

      _runtimeEnabled = !_runtimeEnabled;
      MelonLogger.Msg($"[LuaHotReload] Auto reload enabled: {_runtimeEnabled}");

      if (_runtimeEnabled)
        PrimeExistingFiles();
    }

    public static void Update()
    {
      if (ShutdownState.IsShuttingDown)
        return;

      if (!_runtimeEnabled)
        return;

      if (MoonSharpDebuggerBridge.LastScript == null)
        return;

      DateTime now = DateTime.UtcNow;

      if (now < _nextScanTimeUtc)
      {
        ExecuteDueReloads(now);
        return;
      }

      int intervalMs = Math.Max(100, LuaPatchConfig.HotReloadScanIntervalMs.Value);
      _nextScanTimeUtc = now.AddMilliseconds(intervalMs);

      ScanForChanges(now);
      ExecuteDueReloads(now);
    }

    private static void PrimeExistingFiles()
    {
      LastWriteTimes.Clear();
      PendingReloads.Clear();

      foreach (string path in EnumerateLuaFiles())
      {
        try
        {
          LastWriteTimes[path] = File.GetLastWriteTimeUtc(path);
        }
        catch
        {
        }
      }
    }

    private static void ScanForChanges(DateTime now)
    {
      foreach (string path in EnumerateLuaFiles())
      {
        DateTime writeTime;

        try
        {
          writeTime = File.GetLastWriteTimeUtc(path);
        }
        catch
        {
          continue;
        }

        if (!LastWriteTimes.TryGetValue(path, out DateTime oldWriteTime))
        {
          LastWriteTimes[path] = writeTime;
          continue;
        }

        if (writeTime <= oldWriteTime)
          continue;

        LastWriteTimes[path] = writeTime;
        PendingReloads[path] = now;

        if (LuaPatchConfig.Verbose)
          MelonLogger.Msg($"[LuaHotReload] Change queued: {path}");
      }
    }

    private static void ExecuteDueReloads(DateTime now)
    {
      if (PendingReloads.Count == 0)
        return;

      int debounceMs = Math.Max(0, LuaPatchConfig.HotReloadDebounceMs.Value);
      List<string> duePaths = new List<string>();

      foreach (KeyValuePair<string, DateTime> entry in PendingReloads)
      {
        if ((now - entry.Value).TotalMilliseconds >= debounceMs)
          duePaths.Add(entry.Key);
      }

      foreach (string path in duePaths)
      {
        PendingReloads.Remove(path);

        MelonLogger.Msg($"[LuaHotReload] Reloading: {path}");
        LuaExecutor.ExecutePath(path);
      }
    }

    private static IEnumerable<string> EnumerateLuaFiles()
    {
      if (!Directory.Exists(GamePaths.LuaReloadDir))
        yield break;

      string[] files;

      try
      {
        files = Directory.GetFiles(GamePaths.LuaReloadDir, "*.lua", SearchOption.AllDirectories);
      }
      catch
      {
        yield break;
      }

      foreach (string file in files)
        yield return file;
    }
  }
}
