#!/bin/sh
# Builds build/Booth.app from the Swift package (release config).
set -e
cd "$(dirname "$0")/.."
CONFIG=${CONFIG:-release}
swift build -c "$CONFIG"
BIN=$(swift build -c "$CONFIG" --show-bin-path)
APP=build/Booth.app
rm -rf "$APP"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
cp "$BIN/Booth" "$APP/Contents/MacOS/Booth"
cp Sources/Booth/Resources/booth_drums.lua "$APP/Contents/Resources/"

# Icon from the rendered brand PNGs (regenerate with: Booth --render-brand docs/brand)
ICONSET=build/Booth.iconset
rm -rf "$ICONSET"; mkdir -p "$ICONSET"
for s in 16 32 128 256 512; do
  cp "docs/brand/icon_$s.png" "$ICONSET/icon_${s}x${s}.png"
  d=$((s * 2)); cp "docs/brand/icon_$d.png" "$ICONSET/icon_${s}x${s}@2x.png"
done
iconutil -c icns "$ICONSET" -o "$APP/Contents/Resources/Booth.icns"
rm -rf "$ICONSET"

cat > "$APP/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
  <key>CFBundleName</key><string>Booth</string>
  <key>CFBundleDisplayName</key><string>Booth</string>
  <key>CFBundleIdentifier</key><string>app.booth.Booth</string>
  <key>CFBundleExecutable</key><string>Booth</string>
  <key>CFBundleIconFile</key><string>Booth</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleShortVersionString</key><string>0.1.0</string>
  <key>CFBundleVersion</key><string>1</string>
  <key>LSMinimumSystemVersion</key><string>14.0</string>
  <key>LSApplicationCategoryType</key><string>public.app-category.music</string>
  <key>NSHighResolutionCapable</key><true/>
  <key>NSMicrophoneUsageDescription</key><string>Booth listens while you sing so it can record your take and show how in tune you are.</string>
</dict></plist>
PLIST
codesign --force --sign - "$APP" >/dev/null 2>&1 || true
echo "Built $APP"
