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
  public static class ShutdownState
  {
    private static int _isShuttingDown;

    public static bool IsShuttingDown
    {
      get { return System.Threading.Volatile.Read(ref _isShuttingDown) != 0; }
    }

    public static void Reset()
    {
      System.Threading.Volatile.Write(ref _isShuttingDown, 0);
    }

    public static bool Begin(string source)
    {
      return System.Threading.Interlocked.Exchange(ref _isShuttingDown, 1) == 0;
    }
  }
}
