#!/usr/bin/env bash
# Explicit setup only, for x86-64 Linux (including Ubuntu in WSL).
set -euo pipefail
root="$HOME/.local/share/tlalink/tools/veil"
mkdir -p "$root"
cd "$root"
export PATH="$root/lean-4.36.0-linux/bin:$root/utils/usr/bin:$PATH"
for cmd in git curl sha256sum tar zstd unzip clang ld.lld; do command -v "$cmd" >/dev/null || { echo "Missing $cmd" >&2; exit 1; }; done
fetch() {
  if [[ ! -f "$1" ]]; then
    curl --fail --location --retry 2 "$2" -o "$1.part"
    echo "$3  $1.part" | sha256sum -c -
    mv "$1.part" "$1"
  fi
  echo "$3  $1" | sha256sum -c -
}
fetch lean.tar.zst https://github.com/leanprover/lean4/releases/download/v4.36.0/lean-4.36.0-linux.tar.zst \
  2b7ab1ed8b92d2e6abfaf41344823b510064dbc9c0260cac73eb496ab2dea6eb
fetch veil.tar.gz https://github.com/verse-lab/veil/releases/download/v4.36.0/veil-x86_64-unknown-linux-gnu.tar.gz \
  f64880ac240b289c2c6c241583501e8dc2df15a14cb7d9ecdb0da20fbed15eed
if [[ ! -d upstream ]]; then
  git clone --depth 1 --branch v4.36.0 https://github.com/verse-lab/veil.git upstream
fi
test "$(git -C upstream rev-parse HEAD)" = d618dab314bf67d96f78e1ef226e9b2eb45f9080
git -C upstream diff --exit-code HEAD
if [[ ! -d lean-4.36.0-linux ]]; then tar --zstd -xf lean.tar.zst; fi
if [[ ! -d upstream/.lake/build ]]; then
  mkdir -p upstream/.lake/build
  tar xzf veil.tar.gz -C upstream/.lake/build
fi
cd upstream
"$root/lean-4.36.0-linux/bin/lake" build Veil
