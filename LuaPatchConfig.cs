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
  public static class LuaPatchConfig
  {
    public static MelonPreferences_Category Category;

    public static MelonPreferences_Entry<bool> EnableDebugger;
    public static MelonPreferences_Entry<int> DebugPort;
    public static MelonPreferences_Entry<bool> EnableDumping;
    public static MelonPreferences_Entry<bool> RewriteFriendlyNameToDumpPath;
    public static MelonPreferences_Entry<bool> EnablePrintRedirect;
    public static MelonPreferences_Entry<bool> EnableLuaExec;
    public static MelonPreferences_Entry<bool> EnableSafeIoBridge;
    public static MelonPreferences_Entry<bool> EnableHotReloadWatcher;
    public static MelonPreferences_Entry<int> HotReloadScanIntervalMs;
    public static MelonPreferences_Entry<int> HotReloadDebounceMs;
    public static MelonPreferences_Entry<bool> VerboseLogging;
    public static MelonPreferences_Entry<bool> DisposeDebuggerOnShutdown;
    public static MelonPreferences_Entry<int> DebuggerDisposeTimeoutMs;
    public static MelonPreferences_Entry<bool> ShutdownWatchdogEnabled;
    public static MelonPreferences_Entry<int> ShutdownWatchdogDelayMs;

    public static void Initialize()
    {
      Category = MelonPreferences.CreateCategory("LuaPatch");

      EnableDebugger = Category.CreateEntry("EnableDebuggerUnsafe", false);
      DebugPort = Category.CreateEntry("DebugPort", 41912);
      EnableDumping = Category.CreateEntry("EnableDumping", true);
      RewriteFriendlyNameToDumpPath = Category.CreateEntry("RewriteFriendlyNameToDumpPath", true);
      EnablePrintRedirect = Category.CreateEntry("EnablePrintRedirect", true);
      EnableLuaExec = Category.CreateEntry("EnableLuaExec", true);
      EnableSafeIoBridge = Category.CreateEntry("EnableSafeIoBridge", true);
      EnableHotReloadWatcher = Category.CreateEntry("EnableHotReloadWatcher", false);
      HotReloadScanIntervalMs = Category.CreateEntry("HotReloadScanIntervalMs", 500);
      HotReloadDebounceMs = Category.CreateEntry("HotReloadDebounceMs", 250);
      VerboseLogging = Category.CreateEntry("VerboseLogging", false);
      DisposeDebuggerOnShutdown = Category.CreateEntry("DisposeDebuggerOnShutdown", false);
      DebuggerDisposeTimeoutMs = Category.CreateEntry("DebuggerDisposeTimeoutMs", 1000);
      ShutdownWatchdogEnabled = Category.CreateEntry("ShutdownWatchdogEnabled", true);
      ShutdownWatchdogDelayMs = Category.CreateEntry("ShutdownWatchdogDelayMs", 3000);
    }

    public static bool Verbose
    {
      get { return VerboseLogging != null && VerboseLogging.Value; }
    }
  }
}
