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
  [HarmonyPatch(typeof(Script), nameof(Script.LoadFunction), new[] { typeof(string), typeof(Table), typeof(string) })]
  public static class LuaLoadFunctionPatch
  {
    [HarmonyPrefix]
    public static void Prefix(Script __instance, string __0, Table __1, ref string __2)
    {
      if (ShutdownState.IsShuttingDown)
        return;

      string code = __0;
      string originalFriendlyName = __2;
      string sourceHint = SourceMap.ResolveSourceHint(originalFriendlyName, code, "LoadFunction", out string rewrittenFriendlyName);

      if (!string.IsNullOrEmpty(rewrittenFriendlyName))
        __2 = rewrittenFriendlyName;

      MoonSharpDebuggerBridge.Attach(__instance, sourceHint);

      if (LuaPatchConfig.Verbose)
      {
        MelonLogger.Msg(
          $"[Lua-LoadFunc] Name: {originalFriendlyName} | Length: {StringUtil.GetLength(code)} | Source: {sourceHint}"
        );
      }
    }
  }
}
