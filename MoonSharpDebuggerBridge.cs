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
  public static class MoonSharpDebuggerBridge
  {
    private static MoonSharpVsCodeDebugServer _server;
    private static readonly HashSet<IntPtr> AttachedScripts = new HashSet<IntPtr>();

    public static Script LastScript;
    public static IntPtr LastScriptPtr;

    public static void Start()
    {
      if (ShutdownState.IsShuttingDown)
        return;

      if (!LuaPatchConfig.EnableDebugger.Value)
        return;

      if (_server != null)
        return;

      try
      {
        int port = LuaPatchConfig.DebugPort.Value;

        _server = new MoonSharpVsCodeDebugServer(port);
        _server.Start();

        MelonLogger.Msg($"[MoonSharp Debug] VSCode debug server started at 127.0.0.1:{port}");
      }
      catch (Exception ex)
      {
        _server = null;

        MelonLogger.Error("[MoonSharp Debug] Failed to start debug server:");
        MelonLogger.Error(ex);
      }
    }

    public static void Attach(Script script, string sourceHint)
    {
      if (ShutdownState.IsShuttingDown)
        return;

      if (script == null)
        return;

      IntPtr ptr = GetScriptPointer(script);

      if (ptr == IntPtr.Zero)
        return;

      LastScript = script;
      LastScriptPtr = ptr;

      if (LuaPatchConfig.EnableSafeIoBridge != null && LuaPatchConfig.EnableSafeIoBridge.Value)
        LuaIoBridge.Install(script, sourceHint);

      if (LuaPatchConfig.EnablePrintRedirect.Value)
        LuaPrintRedirect.Install(script, sourceHint);

      if (!LuaPatchConfig.EnableDebugger.Value)
        return;

      Start();

      if (_server == null)
        return;

      if (!AttachedScripts.Add(ptr))
        return;

      string scriptName = CreateScriptName(script, sourceHint);

      try
      {
        _server.AttachToScript(script, scriptName, null);

        MelonLogger.Msg($"[MoonSharp Debug] Attached script: {scriptName}");
      }
      catch (Exception ex)
      {
        string msg = ex.ToString();

        if (
          msg.Contains("already attached") ||
          msg.Contains("Script already attached")
        )
        {
          MelonLogger.Warning($"[MoonSharp Debug] Script already attached: {scriptName}");
          return;
        }

        MelonLogger.Error($"[MoonSharp Debug] Failed to attach script: {scriptName}");
        MelonLogger.Error(ex);
      }
    }

    public static IntPtr GetScriptPointer(Script script)
    {
      try
      {
        return script.Pointer;
      }
      catch
      {
        return new IntPtr(script.GetHashCode());
      }
    }

    private static string CreateScriptName(Script script, string sourceHint)
    {
      string hint = sourceHint;

      if (string.IsNullOrWhiteSpace(hint))
        hint = "unknown";

      try
      {
        if (Path.IsPathRooted(hint))
          hint = Path.GetFileName(hint);
      }
      catch
      {
      }

      hint = LuaDumper.MakeSafeFileName(hint);

      if (hint.Length > 80)
        hint = hint.Substring(0, 80);

      return $"MoonSharp_{script.GetHashCode():X}_{hint}";
    }

    public static void Stop()
    {
      MoonSharpVsCodeDebugServer server = _server;
      _server = null;

      LastScript = null;
      LastScriptPtr = IntPtr.Zero;
      AttachedScripts.Clear();

      if (server == null)
        return;

      if (LuaPatchConfig.DisposeDebuggerOnShutdown == null || !LuaPatchConfig.DisposeDebuggerOnShutdown.Value)
      {
        MelonLogger.Warning("[MoonSharp Debug] Debug server dispose skipped during shutdown. Enable DisposeDebuggerOnShutdown only if needed.");
        return;
      }

      DisposeServerWithTimeout(server);
    }

    private static void DisposeServerWithTimeout(MoonSharpVsCodeDebugServer server)
    {
      int timeoutMs = 1000;

      try
      {
        if (LuaPatchConfig.DebuggerDisposeTimeoutMs != null)
          timeoutMs = Math.Max(100, LuaPatchConfig.DebuggerDisposeTimeoutMs.Value);
      }
      catch
      {
      }

      using (System.Threading.ManualResetEventSlim done = new System.Threading.ManualResetEventSlim(false))
      {
        Exception disposeException = null;
        System.Diagnostics.Stopwatch stopwatch = System.Diagnostics.Stopwatch.StartNew();

        System.Threading.Thread thread = new System.Threading.Thread(() =>
        {
          try
          {
            server.Dispose();
          }
          catch (Exception ex)
          {
            disposeException = ex;
          }
          finally
          {
            done.Set();
          }
        });

        thread.IsBackground = true;
        thread.Name = "LuaPatch MoonSharp Debug Dispose";
        thread.Start();

        if (!done.Wait(timeoutMs))
        {
          MelonLogger.Warning($"[MoonSharp Debug] Dispose timed out after {timeoutMs}ms; continuing shutdown.");
          return;
        }

        if (disposeException != null)
        {
          MelonLogger.Warning("[MoonSharp Debug] Dispose failed during shutdown:");
          MelonLogger.Warning(disposeException.ToString());
          return;
        }

        MelonLogger.Msg($"[MoonSharp Debug] Debug server disposed in {stopwatch.ElapsedMilliseconds}ms.");
      }
    }
  }
}
