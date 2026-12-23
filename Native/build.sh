#!/bin/bash
# Builds Tesseract (with Leptonica) and OpenJPEG as WebAssembly libraries, from the same releases and with the same options as the Linux
# and Android builds (third_party/Tesseract/VENDORING.md, third_party/OpenJPEG/VENDORING.md). Uses the compiler from .NET's wasm-tools
# workload, because the libraries are linked into .NET's native module.
#
#   DOTNET_ROOT=<folder of the .NET SDK> ./build.sh <working folder>
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"; work="${1:?a working folder}"; mkdir -p "$work"; cd "$work"
packs="${DOTNET_ROOT:?}/packs"
pack() { ls -d "$packs/Microsoft.NET.Runtime.Emscripten.3.1.56.$1."*/* | sort -V | tail -1; }
sdk="$(pack Sdk)/tools"
export DOTNET_EMSCRIPTEN_LLVM_ROOT="$sdk/bin" DOTNET_EMSCRIPTEN_BINARYEN_ROOT="$sdk" DOTNET_EMSCRIPTEN_NODE_JS="$(pack Node)/tools/bin/node" EM_CACHE="$(pack Cache)/tools/emscripten/cache" EM_FROZEN_CACHE=1
export PATH="$sdk/emscripten:$PATH"
flags="-O3 -pthread -msimd128 -fwasm-exceptions"

get() { # name address sha256
  [ -f "$1.tar.gz" ] || curl -fsSL -o "$1.tar.gz" "$2"
  echo "$3  $1.tar.gz" | sha256sum -c --quiet
  [ -d "$1" ] || tar xzf "$1.tar.gz"
}
get leptonica-1.87.0 https://github.com/DanBloomberg/leptonica/releases/download/1.87.0/leptonica-1.87.0.tar.gz c73363397f96eb1295602bf44d708a994ad42046c791bf03ea0505d829bdb6a7
get tesseract-5.5.5 https://github.com/tesseract-ocr/tesseract/archive/refs/tags/5.5.5.tar.gz b02cf6f37cfc95be5bf7e4b2d39e51997b1ac41f7beb4e2bd16777bb67561c79
get openjpeg-2.5.4 https://github.com/uclouvain/openjpeg/archive/refs/tags/v2.5.4.tar.gz a695fbe19c0165f295a8531b1e4e855cd94d0875d2f88ec4b61080677e27188a

emcmake cmake -S leptonica-1.87.0 -B build-leptonica -DCMAKE_BUILD_TYPE=Release -DCMAKE_C_FLAGS="$flags" -DBUILD_SHARED_LIBS=OFF -DBUILD_PROG=OFF -DSW_BUILD=OFF \
  -DENABLE_ZLIB=OFF -DENABLE_PNG=OFF -DENABLE_GIF=OFF -DENABLE_JPEG=OFF -DENABLE_TIFF=OFF -DENABLE_WEBP=OFF -DENABLE_OPENJPEG=OFF -DCMAKE_INSTALL_PREFIX="$PWD/prefix"
cmake --build build-leptonica -j"$(nproc)" && cmake --install build-leptonica

# Tesseract selects its matrix code at run time from the processor's features, which are not available in WebAssembly. This patch selects
# the SSE4.1 version, which the compiler translates to WebAssembly SIMD instructions.
python3 - tesseract-5.5.5/src/arch/simddetect.cpp <<'PATCH'
import sys
path = sys.argv[1]; text = open(path).read()
for old, new in (('#  define HAS_CPUID\n', '#  ifndef __EMSCRIPTEN__\n#  define HAS_CPUID\n#  endif\n'),
                 ('  SetDotProduct(DotProductGeneric);\n\n#if defined(HAS_CPUID)', '  SetDotProduct(DotProductGeneric);\n#if defined(__EMSCRIPTEN__) && defined(HAVE_SSE4_1)\n  sse_available_ = true;\n#endif\n\n#if defined(HAS_CPUID)')):
    if new in text: continue
    assert text.count(old) == 1, old
    text = text.replace(old, new)
open(path, 'w').write(text)
PATCH
emcmake cmake -S tesseract-5.5.5 -B build-tesseract -DCMAKE_BUILD_TYPE=Release -DBUILD_SHARED_LIBS=OFF -DBUILD_TRAINING_TOOLS=OFF -DBUILD_TESTS=OFF -DGRAPHICS_DISABLED=ON \
  -DDISABLED_LEGACY_ENGINE=ON -DDISABLE_TIFF=ON -DLEPT_TIFF_RESULT=1 -DDISABLE_ARCHIVE=ON -DDISABLE_CURL=ON -DOPENMP_BUILD=OFF -DSW_BUILD=OFF -DENABLE_CCACHE=OFF -DENABLE_LTO=OFF \
  -DENABLE_PRECOMPILED_HEADERS=OFF -DINSTALL_CONFIGS=OFF -DHAVE_AVX=OFF -DLeptonica_DIR="$PWD/prefix/lib/cmake/leptonica" -DCMAKE_CXX_FLAGS="$flags -DTESSERACT_IMAGEDATA_AS_PIX" -DCMAKE_FIND_ROOT_PATH_MODE_PACKAGE=BOTH
cmake --build build-tesseract --target libtesseract -j"$(nproc)"

emcmake cmake -S openjpeg-2.5.4 -B build-openjpeg -DCMAKE_BUILD_TYPE=Release -DCMAKE_C_FLAGS="$flags" -DBUILD_SHARED_LIBS=OFF -DBUILD_STATIC_LIBS=ON -DBUILD_CODEC=OFF -DBUILD_TESTING=OFF -DBUILD_THIRDPARTY=OFF
cmake --build build-openjpeg -j"$(nproc)"

cp "$(find build-tesseract -name 'libtesseract*.a' | head -1)" "$here/libtesseract.a"
cp prefix/lib/libleptonica.a "$here/libleptonica.a"
cp "$(find build-openjpeg -name 'libopenjp2.a' | head -1)" "$here/openjp2.a"
ls -l "$here"
