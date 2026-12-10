#!/usr/bin/env bash
set -euo pipefail

if [[ "$(uname -s)" != Darwin || "$(uname -m)" != arm64 ]]; then
    printf '%s\n' 'Run on Apple Silicon macOS with Xcode command-line tools and the .NET 10 SDK.' >&2
    exit 1
fi
root="$(cd "$(dirname "$0")/.." && pwd)"
output="$root/artifacts/FreeTape-osx-arm64"
app="$output/FreeTape.app"
identity="${FREETAPE_CODESIGN_IDENTITY:--}"

# Use a new staging directory to avoid stale files in a signed bundle. Do not
# replace a previous build; move it aside before running the script again.
if [[ -e "$app" || -L "$app" ]]; then
    printf '%s\n' "Move the existing bundle out of $app before packaging again." >&2
    exit 1
fi
mkdir -p "$output"
stage="$(mktemp -d "$output/.package.XXXXXX")"
trap 'rm -rf -- "$stage"' EXIT
bundle="$stage/FreeTape.app"
contents="$bundle/Contents"
mkdir -p "$contents/MacOS" "$contents/Resources" "$stage/FreeTape.iconset"
cp "$root/src/FreeTape.MacOS/Packaging/Info.plist" "$contents/Info.plist"
plutil -lint "$contents/Info.plist"

icon="$root/src/FreeTape/Assets/FreeTape.png"
for size in 16 32 128 256 512; do
    sips -z "$size" "$size" "$icon" --out "$stage/FreeTape.iconset/icon_${size}x${size}.png" >/dev/null
    sips -z "$((size * 2))" "$((size * 2))" "$icon" --out "$stage/FreeTape.iconset/icon_${size}x${size}@2x.png" >/dev/null
done
iconutil -c icns -o "$contents/Resources/FreeTape.icns" "$stage/FreeTape.iconset"

# Embed managed assemblies in the apphost: codesign treats loose .dll files in
# Contents/MacOS as unsigned nested code. Keep native dylibs separate and signed.
dotnet publish "$root/src/FreeTape/FreeTape.csproj" -c Release -r osx-arm64 --self-contained true \
    -p:EnableWindowsCapture=false -p:EnableMacOSCapture=true \
    -p:PublishSingleFile=true -p:DebugType=None -o "$contents/MacOS"
# FreeTape does not collect runtime crash dumps. Do not ship the separately signed helper.
rm -f -- "$contents/MacOS/createdump"
xcrun --sdk macosx clang -arch arm64 -mmacosx-version-min=15.0 -dynamiclib -fobjc-arc \
    -O2 -Wall -Wextra -Wno-unused-parameter -Werror=unguarded-availability -fvisibility=hidden \
    -install_name @rpath/libFreeTapeCapture.dylib -o "$contents/MacOS/libFreeTapeCapture.dylib" \
    "$root/src/FreeTape.MacOS/Native/"*.m \
    -framework AppKit -framework AVFoundation -framework AudioToolbox -framework CoreGraphics \
    -framework CoreMedia -framework CoreVideo -framework ScreenCaptureKit

# Sign individual Mach-O libraries before signing their containing app. The
# development default is ad hoc; a Developer ID build uses hardened runtime.
sign=(--force --sign "$identity")
if [[ "$identity" != - ]]; then sign+=(--options runtime --timestamp); fi
while IFS= read -r -d '' library; do
    codesign "${sign[@]}" "$library"
done < <(find "$contents/MacOS" -type f -iname '*.dylib' -print0)
codesign "${sign[@]}" --entitlements "$root/src/FreeTape.MacOS/Packaging/FreeTape.entitlements" "$bundle"
codesign --verify --deep --strict "$bundle"
mv "$bundle" "$app"
printf 'Built %s\n' "$app"
