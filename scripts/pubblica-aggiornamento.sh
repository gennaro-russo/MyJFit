#!/usr/bin/env bash
# Pubblica un APK come aggiornamento: lo copia in docs/update e scrive latest.json.
# L'app li legge dal repository (raw.githubusercontent.com, ramo main): non servono le GitHub Pages.
# Uso: scripts/pubblica-aggiornamento.sh percorso/app-Signed.apk "Novità della versione"
# Prima: alza ApplicationVersion (build) e, se serve, ApplicationDisplayVersion nel csproj dell'app,
# e compila con la chiave fissa della cartella firma/ (PesoForma.keystore + firma.props).
#
# Controlli prima di pubblicare (un APK sbagliato bloccherebbe gli aggiornamenti):
# - package it.pesoforma.app, versione e build dell'APK uguali a quelle del csproj
#   (se no l'app installata vedrebbe sempre una "versione nuova" e chiederebbe di aggiornare all'infinito);
# - firma con la chiave di MyJFit (con un'altra chiave Android rifiuta l'aggiornamento).
set -euo pipefail
apk="$1"; notes="${2:-}"
root="$(cd "$(dirname "$0")/.." && pwd)"
csproj="$root/src/MyJFit.App/MyJFit.App.csproj"
version=$(grep -oP '(?<=<ApplicationDisplayVersion>)[^<]+' "$csproj")
build=$(grep -oP '(?<=<ApplicationVersion>)[^<]+' "$csproj")
package="it.pesoforma.app"
cert="a1c2c170f355a45d8677b77dc3f63196d5b535e38938df621ffb7c0b3d7f9719"
url="https://raw.githubusercontent.com/gennaro-russo/MyJFit/main/docs/update/MyJFit.apk"

tool() {  # cerca uno strumento dell'SDK Android: nel PATH o nell'ultima versione di build-tools
  command -v "$1" 2>/dev/null && return
  local sdk="${ANDROID_HOME:-${ANDROID_SDK_ROOT:-}}"
  [[ -n "$sdk" ]] && ls -d "$sdk"/build-tools/*/"$1" 2>/dev/null | sort -V | tail -1
}
aapt2=$(tool aapt2 || true)
apksigner=$(tool apksigner || true)

if [[ -n "$aapt2" ]]; then
  badging=$("$aapt2" dump badging "$apk")
  got_pkg=$(grep -oP "package: name='\K[^']+" <<<"$badging")
  got_code=$(grep -oP "versionCode='\K[^']+" <<<"$badging")
  got_name=$(grep -oP "versionName='\K[^']+" <<<"$badging")
  [[ "$got_pkg" == "$package" ]] || { echo "ERRORE: l'APK è il package $got_pkg, non $package." >&2; exit 1; }
  [[ "$got_code" == "$build" && "$got_name" == "$version" ]] || {
    echo "ERRORE: l'APK è la $got_name (build $got_code) ma il csproj dice $version (build $build): ricompila." >&2; exit 1; }
else
  echo "Attenzione: aapt2 non trovato, non controllo package e versione dell'APK." >&2
fi
if [[ -n "$apksigner" ]]; then
  got_cert=$("$apksigner" verify --print-certs "$apk" | grep -oP "Signer #1 certificate SHA-256 digest: \K[0-9a-f]+" || true)
  [[ "$got_cert" == "$cert" ]] || {
    echo "ERRORE: APK firmato con un'altra chiave (${got_cert:-nessuna}): Android rifiuterebbe l'aggiornamento." >&2; exit 1; }
else
  echo "Attenzione: apksigner non trovato, non controllo la firma." >&2
fi

mkdir -p "$root/docs/update"
cp "$apk" "$root/docs/update/MyJFit.apk"
sha=$(sha256sum "$root/docs/update/MyJFit.apk" | cut -d' ' -f1)
python3 - "$root/docs/update/latest.json" "$version" "$build" "$sha" "$notes" "$url" <<'PY'
import json, sys
path, version, build, sha, notes, url = sys.argv[1:]
with open(path, "w", encoding="utf-8") as f:
    json.dump({"version": version, "build": int(build), "apk": url, "sha256": sha, "notes": notes}, f, ensure_ascii=False, indent=2)
    f.write("\n")
PY
# Ricontrollo quello che è stato scritto: impronta e build devono corrispondere al file pubblicato.
python3 - "$root/docs/update" "$build" <<'PY'
import hashlib, json, sys, os
folder, build = sys.argv[1], int(sys.argv[2])
info = json.load(open(os.path.join(folder, "latest.json"), encoding="utf-8"))
sha = hashlib.sha256(open(os.path.join(folder, "MyJFit.apk"), "rb").read()).hexdigest()
assert info["sha256"] == sha, "impronta diversa dal file"
assert info["build"] == build and info["apk"].startswith("https://"), "build o indirizzo sbagliati"
PY
echo "Pronto: versione $version (build $build), firma e impronta controllate. Ora: git add -f docs/update && git commit && git push"
