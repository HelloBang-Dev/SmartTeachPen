#!/usr/bin/env bash
# 把 dotnet publish 出来的 linux-x64 目录打成 .deb。
# 用法：bash build/linux/build-deb.sh <publish目录>   （默认 out/linux-x64）
set -euo pipefail

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
PUBLISH_DIR="$(cd "${1:-$REPO_ROOT/out/linux-x64}" && pwd)"
PKG=smartteachpen
ARCH=amd64

VERSION="$(grep -oPm1 '(?<=<Version>)[^<]+' "$REPO_ROOT/SmartTeachPen.App/SmartTeachPen.App.csproj" || echo 0.0.0)"

if [ ! -x "$PUBLISH_DIR/SmartTeachPen" ] && [ ! -f "$PUBLISH_DIR/SmartTeachPen" ]; then
  echo "找不到可执行文件：$PUBLISH_DIR/SmartTeachPen" >&2
  exit 1
fi

STAGE="$(mktemp -d)"
trap 'rm -rf "$STAGE"' EXIT

install -d "$STAGE/DEBIAN" \
           "$STAGE/opt/$PKG" \
           "$STAGE/usr/bin" \
           "$STAGE/usr/share/applications" \
           "$STAGE/usr/share/icons/hicolor/256x256/apps"

cp -a "$PUBLISH_DIR/." "$STAGE/opt/$PKG/"
chmod +x "$STAGE/opt/$PKG/SmartTeachPen"

ln -sf "/opt/$PKG/SmartTeachPen" "$STAGE/usr/bin/$PKG"

sed "s|@EXEC@|/opt/$PKG/SmartTeachPen|g" \
    "$REPO_ROOT/build/linux/$PKG.desktop" > "$STAGE/usr/share/applications/$PKG.desktop"

cp "$REPO_ROOT/SmartTeachPen.App/Assets/logo.png" \
   "$STAGE/usr/share/icons/hicolor/256x256/apps/$PKG.png"

cat > "$STAGE/DEBIAN/control" <<EOF
Package: $PKG
Version: $VERSION
Section: education
Priority: optional
Architecture: $ARCH
Maintainer: HelloBang-Dev <noreply@github.com>
Installed-Size: $(du -sk "$STAGE/opt/$PKG" | cut -f1)
Depends: libx11-6, libice6, libsm6, libfontconfig1, libfreetype6, libxrandr2, libxi6, libxcursor1, libgl1, libegl1, libharfbuzz0b, libappindicator3-1 | libayatana-appindicator3-1
Recommends: scrot | grim | gnome-screenshot
Description: SmartTeachPen 教学大屏批注工具
 面向教室触控大屏的屏幕批注与课堂工具。批注层铺满整屏，支持笔/橡皮/形状/尺规、
 面积擦、点击穿透、竖胶囊主栏与插件扩展。
EOF

mkdir -p "$REPO_ROOT/dist"
OUT="$REPO_ROOT/dist/${PKG}_${VERSION}_${ARCH}.deb"
dpkg-deb --root-owner-group -Zxz --build "$STAGE" "$OUT"
echo "已生成：$OUT"
