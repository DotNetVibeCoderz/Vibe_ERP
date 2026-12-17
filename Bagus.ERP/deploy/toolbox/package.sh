#!/usr/bin/env bash
# Builds the installers of Bagus Toolbox for one platform. The program is self-contained: nobody needs .NET.
#   linux-x64, linux-arm64  a .deb (Debian, Ubuntu) and a .tar.gz with install.sh (any distribution)
#   osx-arm64, osx-x64      a .dmg with Bagus Toolbox.app (built on macOS; elsewhere a .zip with the app)
# Windows: deploy/toolbox/package.ps1.
# Usage: bash deploy/toolbox/package.sh <rid> <output folder>
set -euo pipefail
rid=${1:?rid, for example linux-x64}
mkdir -p "${2:?output folder}"; out=$(cd "$2" && pwd)
root=$(cd "$(dirname "$0")/../.." && pwd)
version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$root/Directory.Build.props")
work=$(mktemp -d); trap 'rm -rf "$work"' EXIT
icon="$root/tools/BagusErp.Toolbox/Assets"

dotnet publish "$root/tools/BagusErp.Toolbox" -c Release -r "$rid" --self-contained -o "$work/app" --nologo -v quiet

desktop_entry() { # $1: the command
  cat <<EOF
[Desktop Entry]
Type=Application
Name=Bagus Toolbox
GenericName=Server maintenance
Comment=Check, back up and move Bagus ERP servers
Comment[id]=Periksa, cadangkan, dan pindahkan server Bagus ERP
Exec=$1
Icon=bagus-toolbox
Terminal=false
Categories=System;Utility;
Keywords=Bagus;ERP;backup;server;ssh;
EOF
}

case $rid in
linux-*)
  arch=${rid#linux-}; [ "$arch" = x64 ] && arch=amd64
  deb="$work/deb"
  mkdir -p "$deb/DEBIAN" "$deb/opt" "$deb/usr/bin" "$deb/usr/share/applications" "$deb/usr/share/icons/hicolor/512x512/apps"
  cp -r "$work/app" "$deb/opt/bagus-toolbox"
  chmod 755 "$deb/opt/bagus-toolbox/bagus-toolbox"
  ln -s /opt/bagus-toolbox/bagus-toolbox "$deb/usr/bin/bagus-toolbox"
  cp "$icon/toolbox.png" "$deb/usr/share/icons/hicolor/512x512/apps/bagus-toolbox.png"
  desktop_entry /opt/bagus-toolbox/bagus-toolbox > "$deb/usr/share/applications/bagus-toolbox.desktop"
  cat > "$deb/DEBIAN/control" <<EOF
Package: bagus-toolbox
Version: $version
Architecture: $arch
Maintainer: Gravicode Studios <noreply@github.com>
Installed-Size: $(du -sk "$deb" | cut -f1)
Depends: libc6, libfontconfig1, libice6, libsm6, libx11-6, libxrandr2, libxi6, libxcursor1
Recommends: openssh-client
Section: admin
Priority: optional
Homepage: https://github.com/DotNetVibeCoderz/Vibe_ERP
Description: Look after Bagus ERP servers
 Bagus Toolbox checks a Bagus ERP server (this computer or one over SSH),
 backs it up and restores it, moves it to a new server, reads its log,
 finds security problems, asks an AI model what it means, fixes known
 problems and writes reports in PDF and Word.
 Dibuat oleh Gravicode Studios dipimpin oleh Kang Fadhil.
EOF
  dpkg-deb --root-owner-group --build "$deb" "$out/bagus-toolbox_${version}_$arch.deb" > /dev/null

  name="bagus-toolbox-$version-$rid"
  mkdir -p "$work/$name"
  cp -r "$work/app" "$work/$name/app"
  cp "$icon/toolbox.png" "$work/$name/bagus-toolbox.png"
  cp "$root/deploy/toolbox/install-toolbox.sh" "$work/$name/install.sh"
  chmod 755 "$work/$name/install.sh" "$work/$name/app/bagus-toolbox"
  tar -C "$work" -czf "$out/$name.tar.gz" "$name"
  ;;
osx-*)
  app="$work/Bagus Toolbox.app"
  mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
  cp -r "$work/app/." "$app/Contents/MacOS/"
  cp "$icon/toolbox.icns" "$app/Contents/Resources/toolbox.icns"
  cat > "$app/Contents/Info.plist" <<EOF
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleName</key><string>Bagus Toolbox</string>
  <key>CFBundleDisplayName</key><string>Bagus Toolbox</string>
  <key>CFBundleIdentifier</key><string>com.gravicode.bagus-toolbox</string>
  <key>CFBundleExecutable</key><string>bagus-toolbox</string>
  <key>CFBundleIconFile</key><string>toolbox</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleShortVersionString</key><string>$version</string>
  <key>CFBundleVersion</key><string>$version</string>
  <key>LSMinimumSystemVersion</key><string>12.0</string>
  <key>LSApplicationCategoryType</key><string>public.app-category.developer-tools</string>
  <key>NSHighResolutionCapable</key><true/>
  <key>NSHumanReadableCopyright</key><string>Dibuat oleh Gravicode Studios dipimpin oleh Kang Fadhil</string>
</dict>
</plist>
EOF
  chmod 755 "$app/Contents/MacOS/bagus-toolbox"
  if command -v hdiutil > /dev/null; then
    # Not notarized: macOS asks once whether to open it (Control-click, Open).
    codesign --force --deep --sign - "$app"
    mkdir "$work/dmg" && mv "$app" "$work/dmg/" && ln -s /Applications "$work/dmg/Applications"
    hdiutil create -volname "Bagus Toolbox" -srcfolder "$work/dmg" -ov -format UDZO "$out/bagus-toolbox-$version-$rid.dmg" > /dev/null
  else
    (cd "$work" && zip -qry "$out/bagus-toolbox-$version-$rid.zip" "Bagus Toolbox.app")
  fi
  ;;
*) echo "Use deploy/toolbox/package.ps1 for Windows; this script builds linux-* and osx-*." >&2; exit 2 ;;
esac
ls -l "$out"
