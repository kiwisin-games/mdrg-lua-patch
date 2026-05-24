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
  public static class GamePaths
  {
    public static string ModsDir;
    public static string GameRoot;
    public static string UserDataDir;
    public static string LuaDumpsDir;
    public static string LuaExecDir;
    public static string LuaReloadDir;

    public static void Initialize()
    {
      ModsDir = Path.GetDirectoryName(typeof(Main).Assembly.Location);

      if (string.IsNullOrEmpty(ModsDir))
        ModsDir = Directory.GetCurrentDirectory();

      DirectoryInfo parent = Directory.GetParent(ModsDir);
      GameRoot = parent != null ? parent.FullName : Directory.GetCurrentDirectory();

      UserDataDir = Path.Combine(GameRoot, "UserData");
      LuaDumpsDir = Path.Combine(UserDataDir, "LuaDumps");
      LuaExecDir = Path.Combine(UserDataDir, "LuaExec");
      LuaReloadDir = Path.Combine(LuaExecDir, "Reload");

      Directory.CreateDirectory(UserDataDir);
      Directory.CreateDirectory(LuaDumpsDir);
      Directory.CreateDirectory(LuaExecDir);
      Directory.CreateDirectory(LuaReloadDir);
    }
  }
}
