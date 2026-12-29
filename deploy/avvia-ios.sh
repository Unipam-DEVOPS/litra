#!/usr/bin/env bash
# Da Terminale sul Mac. Non installa SDK e non modifica il server.
set -euo pipefail
cd "$(dirname "$0")/.."
if [[ "$(uname -s)" != Darwin ]]; then
    echo "Il simulatore e la firma per iPhone richiedono macOS e Xcode." >&2
    exit 2
fi
if ! command -v dotnet >/dev/null || [[ "$(dotnet --version)" != 10.* ]]; then
    echo "Installa .NET SDK 10 per macOS e verifica dotnet --list-sdks." >&2
    exit 2
fi
xcodebuild -version
project=Litra.Mobile/Litra.Mobile.csproj
args=(-t:Run -f net10.0-ios -c Debug -p:LitraPlatform=ios)
case "${1:-simulatore}" in
    simulatore)
        if [[ -n "${2:-}" ]]; then args+=("-p:_DeviceName=:v2:udid=$2"); fi
        ;;
    iphone)
        identifier="${2:-}"
        if [[ -z "$identifier" ]]; then
            read -r -p "Incolla Identifier da Xcode > Devices and Simulators e premi Invio  " identifier
        fi
        if [[ ! "$identifier" =~ ^[a-fA-F0-9-]{24,40}$ ]]; then
            echo "Controlla l’identificativo dell’iPhone in Xcode." >&2
            exit 2
        fi
        args+=(-p:RuntimeIdentifier=ios-arm64 "-p:_DeviceName=$identifier")
        ;;
    *) echo "Usa bash deploy/avvia-ios.sh simulatore oppure bash deploy/avvia-ios.sh iphone" >&2; exit 2 ;;
esac
if [[ -n "${LITRA_IOS_BUNDLE_ID:-}" ]]; then
    if [[ ! "$LITRA_IOS_BUNDLE_ID" =~ ^[A-Za-z0-9.-]+$ ]]; then
        echo "Bundle Identifier non valido." >&2
        exit 2
    fi
    args+=("-p:ApplicationId=$LITRA_IOS_BUNDLE_ID")
fi
exec dotnet build "$project" "${args[@]}"
