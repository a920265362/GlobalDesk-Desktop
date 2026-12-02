#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")"
out="$PWD/dist"
rm -rf "$out"
mkdir -p "$out/stage/GlobalDesk.app/Contents/MacOS" "$out/stage/GlobalDesk.app/Contents/Resources"
app="$out/stage/GlobalDesk.app"
sdk="$(xcrun --sdk macosx --show-sdk-path)"
for arch in arm64 x86_64; do
  xcrun swiftc -parse-as-library -swift-version 5 -O -sdk "$sdk" -target "$arch-apple-macos13.0" \
    GlobalDeskMac.swift -o "$out/GlobalDesk-$arch"
done
lipo -create "$out/GlobalDesk-arm64" "$out/GlobalDesk-x86_64" -output "$app/Contents/MacOS/GlobalDesk"
cp Info.plist "$app/Contents/Info.plist"
cp ../LICENSE "$app/Contents/Resources/LICENSE"
plutil -lint "$app/Contents/Info.plist"
codesign --force --sign - "$app"
codesign --verify --strict --verbose=2 "$app"
lipo -verify_arch arm64 x86_64 "$app/Contents/MacOS/GlobalDesk"
ln -s /Applications "$out/stage/Applications"
hdiutil create -volname "GlobalDesk" -srcfolder "$out/stage" -format UDZO -ov "$out/GlobalDesk-macOS.dmg"
hdiutil verify "$out/GlobalDesk-macOS.dmg"
