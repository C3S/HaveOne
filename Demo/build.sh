#!/bin/sh
# Builds the demo for Linux and packs it: Demo/HaveOne-Demo-<version>-linux.tar.gz
# Needs the .NET SDK (10 or later), nothing else. See README.md.
set -e

here=$(dirname "$(readlink -f "$0")")
root=$(dirname "$here")
version=${1:-$(grep -oE 'AssemblyVersion(Attribute)?\("[0-9.]+' "$root/Properties/AssemblyInfo.cs" | head -1 | cut -d'"' -f2 | cut -d. -f1-3)}
version=${version:-1.0.0}
out="$here/out"
pack="$here/HaveOne-Demo-$version-linux"

rm -rf "$out" "$pack" "$pack.tar.gz"

dotnet publish "$root/HaveOne.Demo.csproj" \
    -c Release -r win-x64 --self-contained true \
    -p:DebugType=none -o "$out"

mkdir -p "$pack"
cp -r "$out" "$pack/app"
cp "$here/run.sh" "$pack/run.sh"
cp "$here/README.md" "$pack/README.md"
cp "$root/LICENSE" "$root/NOTICE.md" "$pack/"
chmod +x "$pack/run.sh"

tar -czf "$pack.tar.gz" -C "$here" "$(basename "$pack")"
rm -rf "$pack"

echo
echo "built: $pack.tar.gz ($(du -h "$pack.tar.gz" | cut -f1))"
