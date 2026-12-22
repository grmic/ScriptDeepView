#!/usr/bin/env bash
# Construit ScriptDeepView.app (application de bureau) pour macOS Apple Silicon.
# Usage : build/macos-app.sh [dossier de sortie]   (par défaut : dist/macos)
set -euo pipefail

root="$(cd "$(dirname "$0")/.." && pwd)"
out="${1:-$root/dist/macos}"
version="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$root/Directory.Build.props")"
app="$out/ScriptDeepView.app"
publish="$out/.publish"

rm -rf "$publish"
dotnet publish "$root/src/ScriptDeepView.Desktop" -c Release -r osx-arm64 --self-contained -o "$publish"

# Remplace le contenu de l'application sans supprimer le dossier .app lui-même (une fenêtre Finder peut l'afficher).
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
rm -rf "$app/Contents/MacOS/"*
cp -R "$publish/." "$app/Contents/MacOS/"
rm -rf "$publish"

cat > "$app/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleName</key><string>ScriptDeepView</string>
  <key>CFBundleDisplayName</key><string>ScriptDeepView</string>
  <key>CFBundleIdentifier</key><string>io.github.grmic.scriptdeepview</string>
  <key>CFBundleVersion</key><string>$version</string>
  <key>CFBundleShortVersionString</key><string>$version</string>
  <key>CFBundleExecutable</key><string>ScriptDeepView</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleDevelopmentRegion</key><string>fr</string>
  <key>CFBundleLocalizations</key><array><string>fr</string><string>en</string></array>
  <key>LSMinimumSystemVersion</key><string>12.0</string>
  <key>LSArchitecturePriority</key><array><string>arm64</string></array>
  <key>NSHighResolutionCapable</key><true/>
</dict>
</plist>
PLIST

# Signature ad hoc (locale) : nécessaire sur Apple Silicon pour lancer un binaire modifié.
if command -v codesign >/dev/null 2>&1; then
  codesign --force --deep --sign - "$app" >/dev/null
fi

echo "Application prête : $app"
