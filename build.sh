#!/usr/bin/env bash
# Builds SMLoader.dll and SpectralMapTools.dll with the .NET SDK's C# compiler (no NuGet needed).
# REFS must contain the game's Managed DLLs (Spectral Map_Data/Managed) plus 0Harmony.dll.
set -e
REFS=${REFS:-./refs}
CSC=${CSC:-$(ls /usr/lib/dotnet/sdk/*/Roslyn/bincore/csc.dll | head -1)}
mkdir -p out
dotnet "$CSC" -nologo -nostdlib -noconfig -langversion:9 -optimize -target:library \
  -out:out/SMLoader.dll -r:$REFS/mscorlib.dll src/SMLoader.cs
dotnet "$CSC" -nologo -nostdlib -noconfig -langversion:9 -optimize -target:library \
  -nowarn:CS0436,CS1701,CS1702,CS0618 -out:out/SpectralMapTools.dll \
  $(for f in mscorlib netstandard System System.Core UnityEngine UnityEngine.CoreModule UnityEngine.PhysicsModule \
     UnityEngine.IMGUIModule UnityEngine.TextRenderingModule UnityEngine.InputLegacyModule UnityEngine.SharedInternalsModule \
     Unity.InputSystem Assembly-CSharp 0Harmony; do echo -n "-r:$REFS/$f.dll "; done) \
  src/SpectralMapTools.cs src/Features.cs src/LevelScan.cs src/EnemyBar.cs src/Watchdog.cs src/Combat.cs src/ScoreTotal.cs src/Speedrun.cs src/Splits.cs src/SpeedrunMode.cs
echo "Built out/SMLoader.dll and out/SpectralMapTools.dll"
