#!/bin/bash
# Genera el .deb y el .tar.gz a partir de lo publicado:
#   dotnet publish linux -c Release -o build-linux
#   bash linux/empaquetar.sh build-linux dist
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd); root=$(dirname "$here")
from=$(realpath "$1"); mkdir -p "$2"; to=$(realpath "$2")
version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$root/src/Rubrica.csproj")
work=$(mktemp -d); trap 'rm -rf "$work"' EXIT
umask 022

app="$work/rubrica-$version"
mkdir "$app"
install -m 755 "$from/rubrica" "$app/"
install -m 644 "$from"/*.so "$root/LICENSE.md" "$root/THIRD-PARTY.md" "$here/LICENSES.txt" "$app/"

deb="$work/deb"
mkdir -p "$deb/DEBIAN" "$deb/usr/lib" "$deb/usr/bin" "$deb/usr/share/applications" "$deb/usr/share/doc/rubrica" "$deb/usr/share/icons/hicolor/256x256/apps"
cp -r "$app" "$deb/usr/lib/rubrica"
mv "$deb/usr/lib/rubrica/"*.md "$deb/usr/lib/rubrica/LICENSES.txt" "$deb/usr/share/doc/rubrica/"
ln -s ../lib/rubrica/rubrica "$deb/usr/bin/rubrica"
install -m 644 "$here/rubrica.desktop" "$deb/usr/share/applications/"
install -m 644 "$here/rubrica.png" "$deb/usr/share/icons/hicolor/256x256/apps/"
cat > "$deb/DEBIAN/control" <<C
Package: rubrica
Version: $version
Architecture: amd64
Maintainer: antonyoandrei <https://github.com/antonyoandrei/rubrica>
Installed-Size: $(du -sk "$deb/usr" | cut -f1)
Depends: libc6, libgcc-s1, libstdc++6, libfontconfig1, libx11-6, libxext6, libxrandr2, libxi6, libxcursor1, libice6, libsm6, libssl3t64 | libssl3, ca-certificates
Recommends: xdg-utils, xdg-desktop-portal
Section: utils
Priority: optional
Homepage: https://github.com/antonyoandrei/rubrica
Description: Sign PDFs with a digital certificate
 PAdES signatures with a .p12 or .pfx certificate and an optional
 signature image, or the signer name and date, on the page.
C

export SOURCE_DATE_EPOCH=${SOURCE_DATE_EPOCH:-1767225600}
find "$work" -exec touch -hd "@$SOURCE_DATE_EPOCH" {} +
dpkg-deb --root-owner-group -Zxz --build "$deb" "$to/rubrica_${version}_amd64.deb"
tar -C "$work" --sort=name --owner=0 --group=0 --numeric-owner --mtime="@$SOURCE_DATE_EPOCH" -c "rubrica-$version" | gzip -9n > "$to/rubrica-$version-linux-x64.tar.gz"
