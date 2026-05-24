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
  public static class SourceMap
  {
    public static string ResolveSourceHint(string originalFriendlyName, string code, string sourceKind, out string rewrittenFriendlyName)
    {
      rewrittenFriendlyName = null;

      if (ShutdownState.IsShuttingDown)
        return originalFriendlyName;

      if (IsExistingFile(originalFriendlyName))
        return originalFriendlyName;

      string dumpedPath = LuaDumper.Dump(originalFriendlyName, code, sourceKind);

      if (!string.IsNullOrEmpty(dumpedPath))
      {
        if (LuaPatchConfig.RewriteFriendlyNameToDumpPath.Value)
          rewrittenFriendlyName = dumpedPath;

        if (LuaPatchConfig.Verbose)
        {
          MelonLogger.Msg(
            "[Lua-SourceMap] FriendlyName remapped:\n" +
            $"  old = {originalFriendlyName}\n" +
            $"  new = {dumpedPath}"
          );
        }

        return dumpedPath;
      }

      return originalFriendlyName;
    }

    private static bool IsExistingFile(string value)
    {
      if (string.IsNullOrWhiteSpace(value))
        return false;

      try
      {
        return Path.IsPathRooted(value) && File.Exists(value);
      }
      catch
      {
        return false;
      }
    }
  }
}
