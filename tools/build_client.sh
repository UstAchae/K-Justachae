#!/bin/sh
# Builds the client and its addon for K-3PS-C. K3PSC: K-3PS-C's released DLL, the one the addon is written against.
cd "$(dirname "$0")/.." || exit 1
D=${DOTNET:-D:/vssm-work/tools/dotnet/dotnet.exe}
GAME=${GAME:-D:/games/SPT-5.0.0}
K3PSC=${K3PSC:-$GAME/BepInEx/plugins/UstAchae-K3PSC/JustachaeThirdPersonCamera.dll}
b() { "$D" build "$@" -c Release -nologo -v q -clp:NoSummary </dev/null || exit 1; }
b client/ClipOnLink/ClipOnLink.csproj
b client/Justachae.csproj
b tools/Publicize/Publicize.csproj
mkdir -p client/_build/k3psc
"$D" tools/Publicize/bin/Release/net10.0/Publicize.dll "$K3PSC" client/_build/k3psc/JustachaeThirdPersonCamera.dll EFTNewCamera "$GAME/BepInEx/core" "$GAME/BepInEx/interop" || exit 1
b client/Eyepieces/Justachae.Eyepieces.csproj
echo built
