#!/bin/sh
# Compiles the F12 entry's plugin against the game's own assemblies. Usage: sh build.sh [game folder]
cd "$(dirname "$0")"
G=${1:-../../..}
CSC=${CSC:-D:/vssm-work/tools/dotnet/sdk/10.0.109/Roslyn/bincore/csc.dll}
mkdir -p bin
${DOTNET:-D:/vssm-work/tools/dotnet/dotnet.exe} "$CSC" -nologo -target:library -optimize+ -nostdlib+ -langversion:latest -out:bin/UstAchae.Justachae.Client.dll \
  -r:$G/EscapeFromTarkov_Data/Managed/mscorlib.dll -r:$G/EscapeFromTarkov_Data/Managed/netstandard.dll -r:$G/EscapeFromTarkov_Data/Managed/UnityEngine.CoreModule.dll \
  -r:$G/EscapeFromTarkov_Data/Managed/UnityEngine.dll -r:$G/BepInEx/core/BepInEx.dll JustachaePlugin.cs
