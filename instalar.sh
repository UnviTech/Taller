#!/bin/bash
# Instala Taller solo para tu usuario. No necesita sudo.
#   ./instalar.sh            publica la app y la instala (o la actualiza)
#   ./instalar.sh --quitar   la desinstala, sin tocar tus copias ni tus ajustes
set -euo pipefail
cd "$(dirname "$(readlink -f "$0")")"

[[ $EUID -ne 0 ]] || { echo "No lo ejecutes con sudo: se instala solo para tu usuario."; exit 1; }
[[ -n ${HOME:-} ]] || { echo "No se sabe cuál es tu carpeta personal (falta HOME)."; exit 1; }

app="$HOME/.local/share/taller"
bin="$HOME/.local/bin"
apps="$HOME/.local/share/applications"
icons="$HOME/.local/share/icons/hicolor/scalable/apps"

# Solo se borra una carpeta que sea de verdad la de Taller.
borrar_app() {
  local carpeta="${1:?}"
  [[ -e $carpeta ]] || return 0
  [[ -x $carpeta/taller && -f $carpeta/taller.dll ]] || { echo "$carpeta existe y no parece de Taller: no se toca."; exit 1; }
  rm -r -- "$carpeta"
}

case ${1:-} in
  --quitar)
    borrar_app "$app"
    rm -f -- "$bin/taller" "$apps/taller.desktop" "$icons/taller.svg"
    echo "Taller desinstalado. Siguen en su sitio tus copias (~/Copias-SQL) y tus ajustes (${XDG_CONFIG_HOME:-~/.config}/taller)."
    exit 0 ;;
  "") ;;
  *) echo "Uso: ./instalar.sh [--quitar]"; exit 1 ;;
esac

export PATH="$HOME/.local/share/mise/shims:$PATH"
[[ -n $(dotnet --list-sdks 2>/dev/null) ]] || { echo "Falta el SDK de .NET 10. Instálalo con: mise use -g dotnet@10"; exit 1; }

mkdir -p "$HOME/.local/share" "$bin" "$apps" "$icons"
nuevo=$(mktemp -d "$HOME/.local/share/taller.XXXXXX")
trap 'rm -rf -- "${nuevo:?}"' EXIT  # Si algo falla no quedan restos.

echo "Publicando…"
# self-contained: lleva dentro su propio .NET, y así no depende de la versión que tenga mise.
dotnet publish src/Taller.App -c Release -r linux-x64 --self-contained -p:DebugType=none -o "$nuevo" -nologo -v quiet

# Se cambia al final y de golpe: si falla la publicación, sigue la versión anterior.
borrar_app "$app"
mv -- "$nuevo" "$app"
chmod 755 "$app"

ln -sfn "$app/taller" "$bin/taller"
install -m 644 taller.svg "$icons/taller.svg"
cat > "$apps/taller.desktop" <<D
[Desktop Entry]
Type=Application
Name=Taller
Comment=SQL Server, proyectos .NET, copias y migraciones
Exec="$app/taller"
Icon=$icons/taller.svg
Categories=Development;
Keywords=sql;docker;dotnet;logs;copias;migraciones;
StartupWMClass=taller
D
echo "Listo. Abre Taller desde Win + Espacio."
if pgrep -x taller >/dev/null; then echo "Había un Taller abierto: ciérralo y vuelve a abrirlo para usar esta versión."; fi
