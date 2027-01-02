#!/usr/bin/env bash
# 把 dotnet publish 出来的 osx-* 目录打成 .app 并压缩。
# 用法：bash build/macos/make-app.sh <publish目录>   （默认 out/osx-arm64）
set -euo pipefail

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
PUBLISH_DIR="$(cd "${1:-$REPO_ROOT/out/osx-arm64}" && pwd)"
APP_NAME="SmartTeachPen.app"
BUNDLE_ID="ink.hellobang.smartteachpen"

VERSION="$(grep -oE '<Version>[^<]+' "$REPO_ROOT/SmartTeachPen.App/SmartTeachPen.App.csproj" | head -1 | cut -d'>' -f2 || echo 0.0.0)"

STAGE="$(mktemp -d)"
trap 'rm -rf "$STAGE"' EXIT

APP="$STAGE/$APP_NAME"
install -d "$APP/Contents/MacOS" "$APP/Contents/Resources"

cp -a "$PUBLISH_DIR/." "$APP/Contents/MacOS/"
chmod +x "$APP/Contents/MacOS/SmartTeachPen"

if [ -f "$REPO_ROOT/SmartTeachPen.App/Assets/AppLogo.ico" ]; then
  sips -s format icns "$REPO_ROOT/SmartTeachPen.App/Assets/logo.png" \
       --out "$APP/Contents/Resources/AppIcon.icns" >/dev/null 2>&1 || true
fi

cat > "$APP/Contents/Info.plist" <<EOF
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleName</key><string>SmartTeachPen</string>
  <key>CFBundleDisplayName</key><string>SmartTeachPen</string>
  <key>CFBundleIdentifier</key><string>$BUNDLE_ID</string>
  <key>CFBundleVersion</key><string>$VERSION</string>
  <key>CFBundleShortVersionString</key><string>$VERSION</string>
  <key>CFBundleExecutable</key><string>SmartTeachPen</string>
  <key>CFBundleIconFile</key><string>AppIcon</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>LSMinimumSystemVersion</key><string>11.0</string>
  <key>NSHighResolutionCapable</key><true/>
  <key>NSPrincipalClass</key><string>NSApplication</string>
  <!-- 录屏/截屏权限说明，缺这条抓屏会直接被系统拒绝 -->
  <key>NSScreenCaptureUsageDescription</key>
  <string>用于采集屏幕内容并叠加批注图层。</string>
  <!-- 全局按键监听需要辅助功能授权 -->
  <key>NSAppleEventsUsageDescription</key>
  <string>用于与 PowerPoint / WPS 放映状态联动。</string>
  <!-- URL 协议 smartteachpen:// 交给本应用，macOS 上只能在这里声明，运行时注册不了 -->
  <key>CFBundleURLTypes</key>
  <array>
    <dict>
      <key>CFBundleURLName</key><string>$BUNDLE_ID</string>
      <key>CFBundleURLSchemes</key><array><string>smartteachpen</string></array>
    </dict>
  </array>
</dict>
</plist>
EOF

mkdir -p "$REPO_ROOT/dist"
OUT="$REPO_ROOT/dist/SmartTeachPen_${VERSION}_$(basename "$PUBLISH_DIR").zip"
( cd "$STAGE" && ditto -c -k --keepParent "$APP_NAME" "$OUT" )
echo "已生成：$OUT"
