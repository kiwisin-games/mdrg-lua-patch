# LuaPatch Split Source - Safe IO Global Injection

Esta versão mantém o shutdown hardening e adiciona o `LuaIoBridge` sandboxed para scripts do jogo/mod, não apenas para `exec.lua`.

## Mudança principal

O `SafeIoBridge` agora é instalado dentro de `MoonSharpDebuggerBridge.Attach(...)`, que é chamado pelos patches:

- `Script.LoadFile(...)`
- `Script.LoadFunction(...)`
- `Script.LoadString(...)`
- `Script.RunFile(...)`
- `Script.RunString(...)`
- `LuaExecutor.ExecutePath(...)`

Isso cobre closures geradas por mods, incluindo nomes de dump como:

```txt
*_OnGameStart_script_*.lua_closure*.lua
```

## Root do IO

Todas as operações continuam presas em:

```txt
UserData/LuaExec
```

Caminhos absolutos e `..` escapando desse root são bloqueados.

## Config

```ini
[LuaPatch]
EnableSafeIoBridge = true
```

## Teste em OnGameStart/mod script

```lua
print("io injected?", io ~= nil)

local f, err = io.open("mod_on_game_start_test.txt", "a")
if not f then
  print("io.open failed:", err)
  return
end

f:write("OnGameStart safe io works\n")
f:close()
```

Arquivo esperado:

```txt
UserData/LuaExec/mod_on_game_start_test.txt
```

## Nota técnica

O `LuaIoBridge` agora usa estado por `Script` MoonSharp. Isso evita que o `exec.lua` e scripts de mods compartilhem acidentalmente handles/default input/output.
