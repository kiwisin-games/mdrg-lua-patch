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
  [HarmonyPatch(typeof(Script), nameof(Script.RunString), new[] { typeof(string) })]
  public static class LuaRunStringPatch
  {
    [HarmonyPrefix]
    public static void Prefix(Script __instance, string __0)
    {
      if (ShutdownState.IsShuttingDown)
        return;

      string code = __0;
      string sourceHint = "RunString";

      MoonSharpDebuggerBridge.Attach(__instance, sourceHint);

      if (LuaPatchConfig.Verbose)
        MelonLogger.Msg($"[Lua-RunString] Length: {StringUtil.GetLength(code)}");

      LuaDumper.Dump(sourceHint, code, sourceHint);
    }
  }
}
