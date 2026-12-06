#!/usr/bin/env bash
# Gera publish/Lumo.exe e installer/Lumo-Instalador-X.Y.Z.exe
# Requer: .NET SDK 10 (com Microsoft.NET.Sdk.WindowsDesktop) e NSIS (makensis).
set -euo pipefail
cd "$(dirname "$0")"
VERSION=$(grep -oP '(?<=<Version>)[^<]+' src/Lumo/Lumo.csproj)
rm -rf publish
dotnet publish src/Lumo/Lumo.csproj -c Release -o publish
(cd installer && makensis -V2 -DVERSION="$VERSION" lumo.nsi)
echo "Pronto: installer/Lumo-Instalador-$VERSION.exe"
