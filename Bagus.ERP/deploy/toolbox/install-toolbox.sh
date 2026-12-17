#!/usr/bin/env bash
# Installs Bagus Toolbox from this folder, for you alone (default) or for everyone (--system, needs root).
#   ./install.sh              ~/.local/opt/bagus-toolbox, command bagus-toolbox in ~/.local/bin, and a menu entry
#   sudo ./install.sh --system  /opt/bagus-toolbox and /usr/local/bin
#   ./install.sh --uninstall    (with --system to remove the system-wide one)
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
system=0; remove=0
for a in "$@"; do
  case $a in
    --system) system=1 ;;
    --uninstall) remove=1 ;;
    -h|--help) sed -n '2,5p' "$0"; exit 0 ;;
    *) echo "Unknown option $a" >&2; exit 2 ;;
  esac
done
if [ $system = 1 ]; then
  [ "$(id -u)" = 0 ] || { echo "--system needs root: sudo $0 $*" >&2; exit 1; }
  dir=/opt/bagus-toolbox; bin=/usr/local/bin; share=/usr/share
else
  dir="$HOME/.local/opt/bagus-toolbox"; bin="$HOME/.local/bin"; share="${XDG_DATA_HOME:-$HOME/.local/share}"
fi
if [ $remove = 1 ]; then
  rm -rf "$dir" "$bin/bagus-toolbox" "$share/applications/bagus-toolbox.desktop" "$share/icons/hicolor/512x512/apps/bagus-toolbox.png"
  echo "Bagus Toolbox removed. Its servers and backups stay in ~/.config/BagusToolbox."
  exit 0
fi
rm -rf "$dir"; mkdir -p "$dir" "$bin" "$share/applications" "$share/icons/hicolor/512x512/apps"
cp -r "$here/app/." "$dir/"
chmod 755 "$dir/bagus-toolbox"
ln -sf "$dir/bagus-toolbox" "$bin/bagus-toolbox"
cp "$here/bagus-toolbox.png" "$share/icons/hicolor/512x512/apps/bagus-toolbox.png"
cat > "$share/applications/bagus-toolbox.desktop" <<EOF
[Desktop Entry]
Type=Application
Name=Bagus Toolbox
GenericName=Server maintenance
Comment=Check, back up and move Bagus ERP servers
Comment[id]=Periksa, cadangkan, dan pindahkan server Bagus ERP
Exec=$dir/bagus-toolbox
Icon=bagus-toolbox
Terminal=false
Categories=System;Utility;
EOF
command -v update-desktop-database > /dev/null && update-desktop-database "$share/applications" 2> /dev/null || true
echo "Bagus Toolbox $("$dir/bagus-toolbox" --version) is installed. Start it from the menu or with: bagus-toolbox"
case ":$PATH:" in *":$bin:"*) ;; *) echo "Add $bin to PATH to start it by name." ;; esac
