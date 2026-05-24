dotnet build -c Release
Copy-Item -Path ".\bin\Release\net6.0\LuaPatch.dll" -Destination ".\Factorial\Mods\" -Force