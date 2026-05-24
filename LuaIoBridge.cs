#nullable disable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

using MelonLoader;
using Il2CppMoonSharp.Interpreter;

namespace MeuMod
{
  /// <summary>
  /// Sandboxed Lua "io" replacement rooted at UserData/LuaExec.
  ///
  /// This intentionally does not expose the host filesystem directly. All string paths are
  /// resolved relative to GamePaths.LuaExecDir and path traversal outside that root is blocked.
  ///
  /// Supported API surface mirrors the common Lua/MoonSharp io API:
  /// io.open, io.close, io.flush, io.input, io.output, io.read, io.write, io.lines, io.type,
  /// and file handles with :close, :flush, :read, :write, :lines, :seek, :setvbuf.
  ///
  /// Important: this bridge is installed per MoonSharp Script. File handles/default input/output
  /// are isolated per Script so game/mod scripts and exec.lua do not corrupt each other's IO state.
  /// </summary>
  public static class LuaIoBridge
  {
    private static readonly object Sync = new object();
    private static readonly Dictionary<IntPtr, SafeIoState> States = new Dictionary<IntPtr, SafeIoState>();

    public static void Install(Script script)
    {
      Install(script, null);
    }

    public static void Install(Script script, string sourceHint)
    {
      if (ShutdownState.IsShuttingDown)
        return;

      if (script == null)
        return;

      if (LuaPatchConfig.EnableSafeIoBridge == null || !LuaPatchConfig.EnableSafeIoBridge.Value)
        return;

      IntPtr ptr = MoonSharpDebuggerBridge.GetScriptPointer(script);

      if (ptr == IntPtr.Zero)
        return;

      SafeIoState state;
      bool created = false;

      lock (Sync)
      {
        if (!States.TryGetValue(ptr, out state))
        {
          state = new SafeIoState(script, ptr);
          States[ptr] = state;
          created = true;
        }
      }

      state.Install(sourceHint, created);
    }

    public static void Shutdown()
    {
      List<SafeIoState> states;

      lock (Sync)
      {
        states = new List<SafeIoState>(States.Values);
        States.Clear();
      }

      foreach (SafeIoState state in states)
      {
        try
        {
          state.Shutdown();
        }
        catch
        {
        }
      }
    }

    private sealed class SafeIoState
    {
      private const string DefaultOutputFileName = "io_output.txt";

      private readonly object StateSync = new object();
      private readonly Dictionary<Table, SafeLuaFile> Handles = new Dictionary<Table, SafeLuaFile>();

      private readonly Script Script;
      private readonly IntPtr ScriptPtr;

      private SafeLuaFile _defaultInput;
      private SafeLuaFile _defaultOutput;
      private bool _installed;

      public SafeIoState(Script script, IntPtr scriptPtr)
      {
        Script = script;
        ScriptPtr = scriptPtr;
      }

      public void Install(string sourceHint, bool created)
      {
        if (_installed)
          return;

        Table io = new Table(Script);

        io["open"] = Callback(IoOpen);
        io["close"] = Callback(IoClose);
        io["flush"] = Callback(IoFlush);
        io["input"] = Callback(IoInput);
        io["output"] = Callback(IoOutput);
        io["read"] = Callback(IoRead);
        io["write"] = Callback(IoWrite);
        io["lines"] = Callback(IoLines);
        io["type"] = Callback(IoType);
        io["tmpfile"] = Callback(IoTmpFile);
        io["popen"] = Callback(IoPopen);

        Script.Globals["io"] = io;
        _installed = true;

        if (LuaPatchConfig.Verbose)
        {
          string hint = string.IsNullOrWhiteSpace(sourceHint) ? "unknown" : sourceHint;
          MelonLogger.Msg($"[Lua-IO] Safe io bridge installed for script {ScriptPtr} | Source: {hint} | Root: {GetRoot()}");
        }
      }

      public void Shutdown()
      {
        List<SafeLuaFile> handles;

        lock (StateSync)
        {
          handles = new List<SafeLuaFile>(Handles.Values);
          Handles.Clear();
          _defaultInput = null;
          _defaultOutput = null;
        }

        foreach (SafeLuaFile handle in handles)
        {
          try
          {
            handle.Close();
          }
          catch
          {
          }
        }
      }

      private DynValue IoOpen(ScriptExecutionContext context, CallbackArguments args)
      {
        string path = GetStringArg(args, 0, null);
        string mode = GetStringArg(args, 1, "r");

        if (string.IsNullOrWhiteSpace(path))
          return NilError("bad argument #1 to 'open' (string expected)");

        return OpenAsDynValue(path, mode, false);
      }

      private DynValue IoClose(ScriptExecutionContext context, CallbackArguments args)
      {
        SafeLuaFile handle = null;

        if (ArgCount(args) > 0 && !IsNil(Arg(args, 0)))
        {
          handle = GetHandleFromDynValue(Arg(args, 0));

          if (handle == null)
            return NilError("bad argument #1 to 'close' (file expected)");
        }
        else
        {
          handle = EnsureDefaultOutput();
        }

        return CloseHandle(handle);
      }

      private DynValue IoFlush(ScriptExecutionContext context, CallbackArguments args)
      {
        SafeLuaFile handle = EnsureDefaultOutput();

        if (handle == null)
          return NilError("no default output file");

        return FlushHandle(handle);
      }

      private DynValue IoInput(ScriptExecutionContext context, CallbackArguments args)
      {
        if (ArgCount(args) <= 0 || IsNil(Arg(args, 0)))
          return FileOrNil(_defaultInput);

        DynValue value = Arg(args, 0);

        if (value.Type == DataType.String)
        {
          DynValue opened = OpenAsDynValue(value.String, "r", false);

          if (opened.Type == DataType.Tuple)
            return opened;

          SafeLuaFile openedHandle = GetHandleFromDynValue(opened);
          _defaultInput = openedHandle;
          return FileOrNil(openedHandle);
        }

        SafeLuaFile handle = GetHandleFromDynValue(value);

        if (handle == null)
          return NilError("bad argument #1 to 'input' (file or string expected)");

        if (!handle.CanRead)
          return NilError("file is not readable");

        _defaultInput = handle;
        return FileOrNil(_defaultInput);
      }

      private DynValue IoOutput(ScriptExecutionContext context, CallbackArguments args)
      {
        if (ArgCount(args) <= 0 || IsNil(Arg(args, 0)))
          return FileOrNil(EnsureDefaultOutput());

        DynValue value = Arg(args, 0);

        if (value.Type == DataType.String)
        {
          DynValue opened = OpenAsDynValue(value.String, "w", false);

          if (opened.Type == DataType.Tuple)
            return opened;

          SafeLuaFile openedHandle = GetHandleFromDynValue(opened);
          _defaultOutput = openedHandle;
          return FileOrNil(openedHandle);
        }

        SafeLuaFile handle = GetHandleFromDynValue(value);

        if (handle == null)
          return NilError("bad argument #1 to 'output' (file or string expected)");

        if (!handle.CanWrite)
          return NilError("file is not writable");

        _defaultOutput = handle;
        return FileOrNil(_defaultOutput);
      }

      private DynValue IoRead(ScriptExecutionContext context, CallbackArguments args)
      {
        SafeLuaFile handle = _defaultInput;

        if (handle == null)
          return NilError("no default input file");

        return ReadFromHandle(handle, args, 0);
      }

      private DynValue IoWrite(ScriptExecutionContext context, CallbackArguments args)
      {
        SafeLuaFile handle = EnsureDefaultOutput();

        if (handle == null)
          return NilError("no default output file");

        return WriteToHandle(handle, args, 0);
      }

      private DynValue IoLines(ScriptExecutionContext context, CallbackArguments args)
      {
        int startIndex = 0;
        SafeLuaFile handle;
        bool closeAtEnd;

        if (ArgCount(args) <= 0 || IsNil(Arg(args, 0)))
        {
          handle = _defaultInput;
          closeAtEnd = false;

          if (handle == null)
            return NilError("no default input file");
        }
        else
        {
          DynValue fileArg = Arg(args, 0);

          if (fileArg.Type != DataType.String)
            return NilError("bad argument #1 to 'lines' (string expected)");

          DynValue opened = OpenAsDynValue(fileArg.String, "r", true);

          if (opened.Type == DataType.Tuple)
            return opened;

          handle = GetHandleFromDynValue(opened);
          closeAtEnd = true;
          startIndex = 1;
        }

        return CreateLinesIterator(handle, closeAtEnd, args, startIndex);
      }

      private DynValue IoType(ScriptExecutionContext context, CallbackArguments args)
      {
        if (ArgCount(args) <= 0 || IsNil(Arg(args, 0)))
          return DynValue.Nil;

        SafeLuaFile handle = GetHandleFromDynValue(Arg(args, 0));

        if (handle == null)
          return DynValue.Nil;

        return DynValue.NewString(handle.Closed ? "closed file" : "file");
      }

      private DynValue IoTmpFile(ScriptExecutionContext context, CallbackArguments args)
      {
        return NilError("io.tmpfile is disabled by LuaPatch safe io");
      }

      private DynValue IoPopen(ScriptExecutionContext context, CallbackArguments args)
      {
        return NilError("io.popen is disabled by LuaPatch safe io");
      }

      private DynValue HandleClose(SafeLuaFile handle, ScriptExecutionContext context, CallbackArguments args)
      {
        return CloseHandle(handle);
      }

      private DynValue HandleFlush(SafeLuaFile handle, ScriptExecutionContext context, CallbackArguments args)
      {
        return FlushHandle(handle);
      }

      private DynValue HandleRead(SafeLuaFile handle, ScriptExecutionContext context, CallbackArguments args)
      {
        return ReadFromHandle(handle, args, GetSelfSkip(args, handle));
      }

      private DynValue HandleWrite(SafeLuaFile handle, ScriptExecutionContext context, CallbackArguments args)
      {
        return WriteToHandle(handle, args, GetSelfSkip(args, handle));
      }

      private DynValue HandleLines(SafeLuaFile handle, ScriptExecutionContext context, CallbackArguments args)
      {
        return CreateLinesIterator(handle, false, args, GetSelfSkip(args, handle));
      }

      private DynValue HandleSeek(SafeLuaFile handle, ScriptExecutionContext context, CallbackArguments args)
      {
        if (handle == null || handle.Closed)
          return NilError("attempt to use a closed file");

        int skip = GetSelfSkip(args, handle);
        string whence = GetStringArg(args, skip, "cur");
        long offset = GetLongArg(args, skip + 1, 0);

        SeekOrigin origin;

        switch (whence)
        {
          case "set":
            origin = SeekOrigin.Begin;
            break;
          case "cur":
            origin = SeekOrigin.Current;
            break;
          case "end":
            origin = SeekOrigin.End;
            break;
          default:
            return NilError("bad argument to 'seek' (invalid option)");
        }

        try
        {
          handle.FlushWriter();
          long position = handle.Stream.Seek(offset, origin);
          handle.ResetReaderAfterSeek();
          return DynValue.NewNumber(position);
        }
        catch (Exception ex)
        {
          return NilError(ex.Message);
        }
      }

      private DynValue HandleSetVBuf(SafeLuaFile handle, ScriptExecutionContext context, CallbackArguments args)
      {
        if (handle == null || handle.Closed)
          return NilError("attempt to use a closed file");

        int skip = GetSelfSkip(args, handle);
        string mode = GetStringArg(args, skip, "full");

        if (mode != "no" && mode != "full" && mode != "line")
          return NilError("bad argument to 'setvbuf' (invalid option)");

        // .NET StreamReader/StreamWriter buffering cannot be changed safely after creation.
        // Accept valid modes for Lua compatibility.
        return DynValue.NewBoolean(true);
      }

      private DynValue OpenAsDynValue(string relativePath, string mode, bool closeOnIteratorEnd)
      {
        try
        {
          SafeLuaFile handle = Open(relativePath, mode, closeOnIteratorEnd);
          return FileOrNil(handle);
        }
        catch (Exception ex)
        {
          return NilError(ex.Message);
        }
      }

      private SafeLuaFile Open(string relativePath, string mode, bool closeOnIteratorEnd)
      {
        mode = NormalizeMode(mode);
        string fullPath = ResolveSafePath(relativePath);
        string directory = Path.GetDirectoryName(fullPath);

        if (!string.IsNullOrEmpty(directory))
          Directory.CreateDirectory(directory);

        FileMode fileMode;
        FileAccess access;
        bool append = false;

        switch (mode)
        {
          case "r":
            fileMode = FileMode.Open;
            access = FileAccess.Read;
            break;
          case "w":
            fileMode = FileMode.Create;
            access = FileAccess.Write;
            break;
          case "a":
            fileMode = FileMode.OpenOrCreate;
            access = FileAccess.Write;
            append = true;
            break;
          case "r+":
            fileMode = FileMode.Open;
            access = FileAccess.ReadWrite;
            break;
          case "w+":
            fileMode = FileMode.Create;
            access = FileAccess.ReadWrite;
            break;
          case "a+":
            fileMode = FileMode.OpenOrCreate;
            access = FileAccess.ReadWrite;
            append = true;
            break;
          default:
            throw new ArgumentException("invalid file mode: " + mode);
        }

        FileStream stream = new FileStream(fullPath, fileMode, access, FileShare.ReadWrite);

        if (append)
          stream.Seek(0, SeekOrigin.End);

        SafeLuaFile handle = new SafeLuaFile();
        handle.Path = fullPath;
        handle.Mode = mode;
        handle.Stream = stream;
        handle.CanRead = access == FileAccess.Read || access == FileAccess.ReadWrite;
        handle.CanWrite = access == FileAccess.Write || access == FileAccess.ReadWrite;
        handle.CloseOnIteratorEnd = closeOnIteratorEnd;
        handle.Table = CreateFileTable(handle);

        lock (StateSync)
        {
          Handles[handle.Table] = handle;
        }

        return handle;
      }

      private Table CreateFileTable(SafeLuaFile handle)
      {
        Table table = new Table(Script);
        handle.Table = table;

        table["close"] = Callback((context, args) => HandleClose(handle, context, args));
        table["flush"] = Callback((context, args) => HandleFlush(handle, context, args));
        table["read"] = Callback((context, args) => HandleRead(handle, context, args));
        table["write"] = Callback((context, args) => HandleWrite(handle, context, args));
        table["lines"] = Callback((context, args) => HandleLines(handle, context, args));
        table["seek"] = Callback((context, args) => HandleSeek(handle, context, args));
        table["setvbuf"] = Callback((context, args) => HandleSetVBuf(handle, context, args));

        return table;
      }

      private DynValue CloseHandle(SafeLuaFile handle)
      {
        if (handle == null)
          return NilError("file expected");

        if (handle.Closed)
          return NilError("attempt to close a closed file");

        try
        {
          handle.Close();

          lock (StateSync)
          {
            if (handle.Table != null)
              Handles.Remove(handle.Table);
          }

          if (_defaultInput == handle)
            _defaultInput = null;

          if (_defaultOutput == handle)
            _defaultOutput = null;

          return DynValue.NewBoolean(true);
        }
        catch (Exception ex)
        {
          return NilError(ex.Message);
        }
      }

      private DynValue FlushHandle(SafeLuaFile handle)
      {
        if (handle == null || handle.Closed)
          return NilError("attempt to use a closed file");

        try
        {
          handle.FlushWriter();
          handle.Stream.Flush();
          return DynValue.NewBoolean(true);
        }
        catch (Exception ex)
        {
          return NilError(ex.Message);
        }
      }

      private DynValue ReadFromHandle(SafeLuaFile handle, CallbackArguments args, int startIndex)
      {
        if (handle == null || handle.Closed)
          return NilError("attempt to use a closed file");

        if (!handle.CanRead)
          return NilError("file is not readable");

        try
        {
          handle.FlushWriter();
          handle.EnsureReader();

          int count = ArgCount(args) - startIndex;

          if (count <= 0)
            return ReadSingle(handle, "*l");

          List<DynValue> results = new List<DynValue>();

          for (int i = startIndex; i < ArgCount(args); i++)
          {
            DynValue format = Arg(args, i);
            DynValue readResult = ReadSingle(handle, format);
            results.Add(readResult);

            if (IsNil(readResult))
              break;
          }

          if (results.Count == 1)
            return results[0];

          return DynValue.NewTuple(results.ToArray());
        }
        catch (Exception ex)
        {
          return NilError(ex.Message);
        }
      }


      private DynValue ReadFromFormats(SafeLuaFile handle, List<DynValue> formats)
      {
        if (formats == null || formats.Count <= 0)
          return ReadSingle(handle, "*l");

        List<DynValue> results = new List<DynValue>();

        foreach (DynValue format in formats)
        {
          DynValue readResult = ReadSingle(handle, format);
          results.Add(readResult);

          if (IsNil(readResult))
            break;
        }

        if (results.Count == 1)
          return results[0];

        return DynValue.NewTuple(results.ToArray());
      }

      private DynValue ReadSingle(SafeLuaFile handle, DynValue format)
      {
        if (IsNil(format))
          return ReadLine(handle);

        if (format.Type == DataType.Number)
          return ReadChars(handle, (int)format.Number);

        if (format.Type != DataType.String)
          return NilError("bad argument to 'read' (invalid format)");

        return ReadSingle(handle, format.String);
      }

      private DynValue ReadSingle(SafeLuaFile handle, string format)
      {
        switch (format)
        {
          case "*l":
          case "l":
            return ReadLine(handle);
          case "*L":
          case "L":
            return ReadLineWithNewline(handle);
          case "*a":
          case "a":
            return ReadAll(handle);
          case "*n":
          case "n":
            return ReadNumber(handle);
          default:
            if (int.TryParse(format, NumberStyles.Integer, CultureInfo.InvariantCulture, out int count))
              return ReadChars(handle, count);

            return NilError("bad argument to 'read' (invalid format)");
        }
      }

      private DynValue ReadLine(SafeLuaFile handle)
      {
        string line = handle.Reader.ReadLine();
        return line == null ? DynValue.Nil : DynValue.NewString(line);
      }

      private DynValue ReadLineWithNewline(SafeLuaFile handle)
      {
        string line = handle.Reader.ReadLine();

        if (line == null)
          return DynValue.Nil;

        if (handle.Reader.EndOfStream)
          return DynValue.NewString(line);

        return DynValue.NewString(line + "\n");
      }

      private DynValue ReadAll(SafeLuaFile handle)
      {
        string value = handle.Reader.ReadToEnd();
        return DynValue.NewString(value ?? string.Empty);
      }

      private DynValue ReadNumber(SafeLuaFile handle)
      {
        StringBuilder sb = new StringBuilder();

        while (!handle.Reader.EndOfStream)
        {
          int peek = handle.Reader.Peek();

          if (peek < 0)
            break;

          char c = (char)peek;

          if (!char.IsWhiteSpace(c))
            break;

          handle.Reader.Read();
        }

        while (!handle.Reader.EndOfStream)
        {
          int peek = handle.Reader.Peek();

          if (peek < 0)
            break;

          char c = (char)peek;

          if (char.IsWhiteSpace(c))
            break;

          sb.Append(c);
          handle.Reader.Read();
        }

        if (sb.Length == 0)
          return DynValue.Nil;

        if (double.TryParse(sb.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double number))
          return DynValue.NewNumber(number);

        return DynValue.Nil;
      }

      private DynValue ReadChars(SafeLuaFile handle, int count)
      {
        if (count < 0)
          return NilError("bad argument to 'read' (negative count)");

        if (count == 0)
          return handle.Reader.EndOfStream ? DynValue.Nil : DynValue.NewString(string.Empty);

        char[] buffer = new char[count];
        int read = handle.Reader.Read(buffer, 0, count);

        if (read <= 0)
          return DynValue.Nil;

        return DynValue.NewString(new string(buffer, 0, read));
      }

      private DynValue WriteToHandle(SafeLuaFile handle, CallbackArguments args, int startIndex)
      {
        if (handle == null || handle.Closed)
          return NilError("attempt to use a closed file");

        if (!handle.CanWrite)
          return NilError("file is not writable");

        try
        {
          handle.EnsureWriter();

          for (int i = startIndex; i < ArgCount(args); i++)
          {
            DynValue value = Arg(args, i);
            handle.Writer.Write(ToLuaWriteString(value));
          }

          handle.Writer.Flush();
          return FileOrNil(handle);
        }
        catch (Exception ex)
        {
          return NilError(ex.Message);
        }
      }

      private DynValue CreateLinesIterator(SafeLuaFile handle, bool closeAtEnd, CallbackArguments originalArgs, int startIndex)
      {
        if (handle == null || handle.Closed)
          return NilError("attempt to use a closed file");

        if (!handle.CanRead)
          return NilError("file is not readable");

        List<DynValue> formats = new List<DynValue>();

        for (int i = startIndex; i < ArgCount(originalArgs); i++)
          formats.Add(Arg(originalArgs, i));

        return Callback((context, args) =>
        {
          if (handle.Closed)
            return DynValue.Nil;

          DynValue line;

          if (formats.Count == 0)
          {
            line = ReadLine(handle);
          }
          else
          {
            line = ReadFromFormats(handle, formats);
          }

          if (IsNil(line) && closeAtEnd)
            CloseHandle(handle);

          return line;
        });
      }

      private SafeLuaFile EnsureDefaultOutput()
      {
        if (_defaultOutput != null && !_defaultOutput.Closed)
          return _defaultOutput;

        _defaultOutput = Open(DefaultOutputFileName, "a", false);
        return _defaultOutput;
      }

      private SafeLuaFile GetHandleFromDynValue(DynValue value)
      {
        if (IsNil(value) || value.Type != DataType.Table)
          return null;

        lock (StateSync)
        {
          if (Handles.TryGetValue(value.Table, out SafeLuaFile handle))
            return handle;
        }

        return null;
      }

      private int GetSelfSkip(CallbackArguments args, SafeLuaFile handle)
      {
        if (ArgCount(args) <= 0 || handle == null || handle.Table == null)
          return 0;

        DynValue first = Arg(args, 0);

        if (first.Type == DataType.Table && ReferenceEquals(first.Table, handle.Table))
          return 1;

        return 0;
      }

      private string ResolveSafePath(string relativePath)
      {
        if (string.IsNullOrWhiteSpace(relativePath))
          throw new ArgumentException("path is empty");

        if (Path.IsPathRooted(relativePath))
          throw new UnauthorizedAccessException("absolute paths are not allowed");

        string normalized = relativePath
          .Replace('/', Path.DirectorySeparatorChar)
          .Replace('\\', Path.DirectorySeparatorChar);

        string root = GetRoot();
        string fullPath = Path.GetFullPath(Path.Combine(root, normalized));

        string rootTrimmed = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string rootWithSeparator = rootTrimmed + Path.DirectorySeparatorChar;

        if (!fullPath.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(fullPath, rootTrimmed, StringComparison.OrdinalIgnoreCase))
        {
          throw new UnauthorizedAccessException("path escapes LuaExec directory");
        }

        return fullPath;
      }

      private string GetRoot()
      {
        string root = GamePaths.LuaExecDir;

        if (string.IsNullOrWhiteSpace(root))
          root = Path.Combine(Directory.GetCurrentDirectory(), "UserData", "LuaExec");

        Directory.CreateDirectory(root);
        return Path.GetFullPath(root);
      }

      private string NormalizeMode(string mode)
      {
        if (string.IsNullOrWhiteSpace(mode))
          return "r";

        mode = mode.Replace("b", string.Empty).Trim();

        if (mode == "")
          return "r";

        // Accept both r+b and rb+ spellings after removing b.
        return mode;
      }

      private string ToLuaWriteString(DynValue value)
      {
        if (IsNil(value))
          return "nil";

        switch (value.Type)
        {
          case DataType.String:
            return value.String;
          case DataType.Number:
            return value.Number.ToString(CultureInfo.InvariantCulture);
          case DataType.Boolean:
            return value.Boolean ? "true" : "false";
          default:
            return value.ToPrintString();
        }
      }

      private string GetStringArg(CallbackArguments args, int index, string defaultValue)
      {
        if (index >= ArgCount(args) || IsNil(Arg(args, index)))
          return defaultValue;

        DynValue value = Arg(args, index);

        if (value.Type == DataType.String)
          return value.String;

        return value.ToPrintString();
      }

      private long GetLongArg(CallbackArguments args, int index, long defaultValue)
      {
        if (index >= ArgCount(args) || IsNil(Arg(args, index)))
          return defaultValue;

        DynValue value = Arg(args, index);

        if (value.Type == DataType.Number)
          return (long)value.Number;

        if (long.TryParse(value.ToPrintString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long result))
          return result;

        return defaultValue;
      }

      private DynValue FileOrNil(SafeLuaFile handle)
      {
        if (handle == null || handle.Table == null)
          return DynValue.Nil;

        return DynValue.NewTable(handle.Table);
      }

      private DynValue NilError(string message)
      {
        return DynValue.NewTuple(DynValue.Nil, DynValue.NewString(message ?? "unknown error"));
      }

      private bool IsNil(DynValue value)
      {
        return value == null || value.Type == DataType.Nil || value.Type == DataType.Void;
      }

      private DynValue Arg(CallbackArguments args, int index)
      {
        if (args == null || index < 0 || index >= ArgCount(args))
          return DynValue.Nil;

        return args[index];
      }

      private int ArgCount(CallbackArguments args)
      {
        return args == null ? 0 : args.Count;
      }

      private DynValue Callback(Func<ScriptExecutionContext, CallbackArguments, DynValue> callback)
      {
        return DynValue.NewCallback(callback);
      }
    }

    private sealed class SafeLuaFile
    {
      public string Path;
      public string Mode;
      public FileStream Stream;
      public StreamReader Reader;
      public StreamWriter Writer;
      public bool CanRead;
      public bool CanWrite;
      public bool Closed;
      public bool CloseOnIteratorEnd;
      public Table Table;

      public void EnsureReader()
      {
        if (Reader != null)
          return;

        Reader = new StreamReader(Stream, Encoding.UTF8, true, 1024, true);
      }

      public void EnsureWriter()
      {
        if (Writer != null)
          return;

        Writer = new StreamWriter(Stream, new UTF8Encoding(false), 1024, true);
      }

      public void FlushWriter()
      {
        if (Writer != null)
          Writer.Flush();
      }

      public void ResetReaderAfterSeek()
      {
        if (Reader == null)
          return;

        Reader.DiscardBufferedData();
      }

      public void Close()
      {
        if (Closed)
          return;

        Closed = true;

        try
        {
          if (Writer != null)
            Writer.Flush();
        }
        catch
        {
        }

        try
        {
          if (Reader != null)
            Reader.Dispose();
        }
        catch
        {
        }

        try
        {
          if (Writer != null)
            Writer.Dispose();
        }
        catch
        {
        }

        try
        {
          if (Stream != null)
            Stream.Dispose();
        }
        catch
        {
        }
      }
    }
  }
}
