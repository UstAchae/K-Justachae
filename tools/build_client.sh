#!/bin/sh
# Builds the client and its addons. K3PSC, VANILLA: the released DLLs of K-3PS-C and of K-3PS-C's NVGs for Vanilla, the ones the addons are written against.
cd "$(dirname "$0")/.." || exit 1
D=${DOTNET:-D:/vssm-work/tools/dotnet/dotnet.exe}
GAME=${GAME:-D:/games/SPT-5.0.0}
K3PSC=${K3PSC:-$GAME/BepInEx/plugins/UstAchae-K3PSC/JustachaeThirdPersonCamera.dll}
VANILLA=${VANILLA:-$GAME/BepInEx/plugins/UstAchae-K-NVGs-for-Vanilla/KNvgsVanilla.dll}
b() { "$D" build "$@" -c Release -nologo -v q -clp:NoSummary </dev/null || exit 1; }
b client/ClipOnLink/ClipOnLink.csproj
b client/Justachae.csproj
b tools/Publicize/Publicize.csproj
mkdir -p client/_build/k3psc
"$D" tools/Publicize/bin/Release/net10.0/Publicize.dll "$K3PSC" client/_build/k3psc/JustachaeThirdPersonCamera.dll EFTNewCamera "$GAME/BepInEx/core" "$GAME/BepInEx/interop" || exit 1
b client/Eyepieces/Justachae.Eyepieces.csproj
mkdir -p client/_build/knvgs
"$D" tools/Publicize/bin/Release/net10.0/Publicize.dll "$VANILLA" client/_build/knvgs/KNvgsVanilla.dll KNvgsVanilla "$GAME/BepInEx/core" "$GAME/BepInEx/interop" || exit 1
b client/EyepiecesVanilla/Justachae.Vanilla.csproj
echo built
