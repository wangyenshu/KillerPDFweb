#!/usr/bin/env bash
# Downloads the KillerPDF source and builds the web app from it.
#
# Usage: ./build.sh            Release build
#        ./build.sh --dev      Development build: compiles much faster, but pages render more slowly
#        ./build.sh --fetch    Only download the KillerPDF source
#
# The finished site is written to site/. The source and all intermediate files are in build/, which can be deleted at any time.
# Requires Git, Python 3 and the .NET SDK version specified in KillerPDF's global.json.
set -euo pipefail

# KillerPDF 2.0.1. web.py modifies this version of the source, so another version can require changes there.
KILLERPDF_REPOSITORY=https://github.com/SteveTheKiller/KillerPDF.git
KILLERPDF_COMMIT=85f6c766fde6f693ecb119e4a26d71ee5217fa7a
# Tested version of the .NET WebAssembly workload. Update it together with the SDK version in global.json.
WASM_TOOLS=10.0.405.2

mode="${1:---release}"
case "$mode" in
  --release | --dev | --fetch) ;;
  -h | --help) sed -n '2,9s/^# \{0,1\}//p' "$0"; exit ;;
  *) echo "Unknown option: $mode. See ./build.sh --help." >&2; exit 2 ;;
esac
need() { command -v "$1" > /dev/null || { echo "$1 is required but was not found." >&2; exit 1; }; }

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
source="$here/build/KillerPDF"
output="$here/build/out"

# Git verifies that the downloaded files match the commit hash.
need git
if [ "$(git -C "$source" rev-parse --quiet --verify HEAD 2> /dev/null || true)" != "$KILLERPDF_COMMIT" ] || [ ! -f "$source/global.json" ]; then
  echo "Downloading KillerPDF $KILLERPDF_COMMIT"
  rm -rf "$here/build/KillerPDF"
  git init --quiet "$source"
  git -C "$source" fetch --quiet --depth 1 "$KILLERPDF_REPOSITORY" "$KILLERPDF_COMMIT"
  git -C "$source" -c advice.detachedHead=false checkout --quiet "$KILLERPDF_COMMIT"
fi
if [ "$mode" = --fetch ]; then exit; fi

need python3
need dotnet
# The projects refer to the KillerPDF source as their parent folder, so they are built from a copy inside it. The main project's bin and obj
# folders are kept for incremental builds.
mkdir -p "$source/Web"
find "$source/Web" -mindepth 1 -maxdepth 1 ! -name bin ! -name obj -exec rm -rf {} +
tar -C "$here" --exclude=./build --exclude=./site --exclude=./.git --exclude=bin --exclude=obj -cf - . | tar -C "$source/Web" -xf -

# global.json selects the SDK, so dotnet has to run inside the source folder.
cd "$source/Web"
dotnet --version > /dev/null
workloads="$(dotnet workload list)"
if ! grep -q '^wasm-tools ' <<< "$workloads"; then
  dotnet workload install wasm-tools --version "$WASM_TOOLS"
fi

options=(-p:UseSharedCompilation=false -nodeReuse:false)
if [ "$mode" = --dev ]; then
  options+=(-p:PublishTrimmed=false)
else
  # Compiling one large file at a time with -O1 limits memory use. The largest file still requires about 6 GB.
  options+=(-p:RunAOTCompilation=true -p:DisableParallelEmccCompile=true -p:EmccCompileOptimizationFlag=-O1 -p:EmccLinkOptimizationFlag=-O1)
fi
rm -rf "$here/build/out"
dotnet publish KillerPDF.Web.csproj --configuration Release --output "$output" "${options[@]}"
python3 pack.py "$output" "$here/site"
echo "Done. To start the app, run: python3 site/serve.py"
