#!/usr/bin/env bash
set -euo pipefail
root="$HOME/.local/share/tlalink/tools/veil"
lean="$root/lean-4.36.0-linux"
veil="$root/upstream"
export PATH="$lean/bin:$root/utils/usr/bin:/usr/bin:/bin"
test "$(git -C "$veil" rev-parse HEAD)" = d618dab314bf67d96f78e1ef226e9b2eb45f9080
test -f "$veil/.lake/build/lib/lean/Veil.olean"
case "$1" in
  fingerprint)
    cd "$root"
    {
      sha256sum upstream/lake-manifest.json upstream/lean-toolchain
      find lean-4.36.0-linux/bin lean-4.36.0-linux/lib upstream/.lake/build/lib \
        upstream/.lake/packages -type f \( -name lean -o -name '*.olean*' -o -name '*.ir' \
        -o -name '*.so*' -o -name cvc5 -o -name '*.lean' \) -print0 |
        LC_ALL=C sort -z | xargs -0 sha256sum
    } | sha256sum | cut -d' ' -f1
    ;;
  kind-index|index|trace|inductive|temporal-proof|model-check|temporal-check|verify)
    export LEAN_PATH="$veil/.lake/build/lib/lean"
    for d in "$veil"/.lake/packages/*/.lake/build/lib/lean; do LEAN_PATH="$LEAN_PATH:$d"; done
    export TLALINK_MODE="$1" TLALINK_PROPERTY="${2:-}"
    if [[ -f primitive-modules.txt ]]; then
      while IFS= read -r module; do
        [[ "$module" =~ ^[A-Za-z_][A-Za-z0-9_]*$ && -f "$module.lean" ]] ||
          { echo "Invalid selected Veil primitive module" >&2; exit 2; }
        "$lean/bin/lean" --load-dynlib="$veil/.lake/packages/cvc5/.lake/build/lib/libcvc5_cvc5.so" \
          -o "$module.olean" "$module.lean"
      done < primitive-modules.txt
      export LEAN_PATH=".:$LEAN_PATH"
    fi
    if [[ "$1" = verify ]]; then
      [[ "$2" =~ ^[A-Za-z_][A-Za-z0-9_]*$ ]] || { echo "Invalid Lean module name" >&2; exit 2; }
      while IFS= read -r source; do
        source="${source%$'\r'}"
        [[ "$source" =~ ^[A-Za-z_][A-Za-z0-9_]*\.lean$ && -f "$source" ]] ||
          { echo "Invalid Lean proof source" >&2; exit 2; }
        "$lean/bin/lean" -DwarningAsError=true \
          --load-dynlib="$veil/.lake/packages/cvc5/.lake/build/lib/libcvc5_cvc5.so" \
          -o "${source%.lean}.olean" "$source"
        export LEAN_PATH=".:$LEAN_PATH"
      done < sources.txt
      { cat "$2.lean"; while IFS= read -r theorem; do
          theorem="${theorem%$'\r'}"
          [[ "$theorem" =~ ^[A-Za-z_][A-Za-z0-9_.]*$ ]] || { echo "Invalid theorem name" >&2; exit 2; }
          printf '#check %s\n#print axioms %s\n' "$theorem" "$theorem"
        done < theorems.txt; } > TheoremAudit.lean
      "$lean/bin/lean" -DwarningAsError=true \
        --load-dynlib="$veil/.lake/packages/cvc5/.lake/build/lib/libcvc5_cvc5.so" \
        TheoremAudit.lean > theorem-audit.log
      exit 0
    fi
    if [[ "$1" = kind-index ]]; then
      [[ "$2" =~ ^[A-Za-z_][A-Za-z0-9_]*$ ]] || { echo "Invalid Veil kind name" >&2; exit 2; }
      [[ -s kind-operators.json ]] || { echo "Missing Veil kind operators" >&2; exit 2; }
      export TLALINK_KIND_MODULE="$2" TLALINK_KIND_OPERATORS="$(cat kind-operators.json)"
      "$lean/bin/lean" --load-dynlib="$veil/.lake/packages/cvc5/.lake/build/lib/libcvc5_cvc5.so" -o "$2.olean" "$2.lean"
      export LEAN_PATH=".:$LEAN_PATH"
      "$lean/bin/lean" --load-dynlib="$veil/.lake/packages/cvc5/.lake/build/lib/libcvc5_cvc5.so" Model.lean
      exit 0
    fi
    if [[ "${3:-interpreted}" = compiled ]]; then
      command -v clang >/dev/null || { echo "Compiled Veil requires clang in WSL" >&2; exit 2; }
      command -v ld.lld >/dev/null || { echo "Compiled Veil requires ld.lld in WSL" >&2; exit 2; }
      printf 'import Lake\nopen Lake DSL\nrequire veil from "%s"\npackage tlalinkcheck where\n' "$veil" > lakefile.lean
      cp "$veil/lean-toolchain" lean-toolchain
      mkdir -p .lake
      ln -s "$veil/.lake/packages" .lake/packages
      trap 'unlink .lake/packages' EXIT
    fi
    "$lean/bin/lean" --load-dynlib="$veil/.lake/packages/cvc5/.lake/build/lib/libcvc5_cvc5.so" Model.lean
    ;;
  *) exit 2 ;;
esac
