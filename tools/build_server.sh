#!/bin/sh
# Builds the server parts, the joining tool and the metadata against the 5.0.0 server (Directory.Build.props).
cd "$(dirname "$0")/.." || exit 1
D=${DOTNET:-D:/vssm-work/tools/dotnet/dotnet.exe}
b() { "$D" build "$@" -c Release -nologo -v q -clp:NoSummary </dev/null || exit 1; }
b trader/UstAchae.Justachae.csproj
for m in Envgb:envgb Fpano:fpano Ecoti:ecoti; do b items/${m#*:}/server/src/UstAchae.${m%:*}.csproj; done
b items/cliponsight/pvs22/ServerSource/UstAchae.ClipOnSight.csproj -o items/cliponsight/pvs22/ServerSource/bin/Release/all -p:DefineConstants=CLIPON_ALL
b collection/ServerSource/UstAchae.Collection.csproj
b collection/PackRedirect/PackRedirect.csproj -o collection/PackRedirect/bin/out
echo built
