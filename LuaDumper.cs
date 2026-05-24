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
  public static class LuaDumper
  {
    private static readonly object FileLock = new object();

    public static string Dump(string name, string code, string sourceKind)
    {
      if (ShutdownState.IsShuttingDown)
        return null;

      if (!LuaPatchConfig.EnableDumping.Value)
        return null;

      if (string.IsNullOrEmpty(code))
        return null;

      try
      {
        string safeName = MakeSafeFileName(name);

        if (string.IsNullOrWhiteSpace(safeName) || safeName == "unknown")
          safeName = sourceKind;

        string hash = GetShortHash(code);
        string fileName = AddHashBeforeExtension(safeName, hash);
        string path = Path.Combine(GamePaths.LuaDumpsDir, fileName);

        lock (FileLock)
        {
          File.WriteAllText(path, code, Encoding.UTF8);
        }

        if (LuaPatchConfig.Verbose)
          MelonLogger.Msg($"[Lua-Dump] {path}");

        return path;
      }
      catch (Exception ex)
      {
        MelonLogger.Error("[Lua-Dump] Failed to dump Lua script:");
        MelonLogger.Error(ex);
        return null;
      }
    }

    public static string MakeSafeFileName(string name)
    {
      if (string.IsNullOrWhiteSpace(name))
        name = "unknown";

      string normalized = name.Trim();

      try
      {
        if (Path.IsPathRooted(normalized))
          normalized = Path.GetFileName(normalized);
      }
      catch
      {
      }

      normalized = normalized.Replace('\\', '_').Replace('/', '_').Replace(':', '_');
      string safeName = Regex.Replace(normalized, @"[^\w\-.]+", "_");
      safeName = safeName.Trim('_', '.', ' ');

      if (string.IsNullOrWhiteSpace(safeName))
        safeName = "unknown";

      if (safeName.Length > 160)
        safeName = safeName.Substring(0, 160);

      return safeName;
    }

    private static string AddHashBeforeExtension(string safeName, string hash)
    {
      string ext = Path.GetExtension(safeName);
      string withoutExt = Path.GetFileNameWithoutExtension(safeName);

      if (string.IsNullOrWhiteSpace(ext))
        ext = ".lua";

      if (!ext.Equals(".lua", StringComparison.OrdinalIgnoreCase))
        ext += ".lua";

      if (string.IsNullOrWhiteSpace(withoutExt))
        withoutExt = "script";

      return $"{withoutExt}_{hash}{ext}";
    }

    private static string GetShortHash(string text)
    {
      using (SHA256 sha = SHA256.Create())
      {
        byte[] bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(text ?? string.Empty));
        return BitConverter.ToString(bytes, 0, 4).Replace("-", string.Empty).ToLowerInvariant();
      }
    }
  }
}
