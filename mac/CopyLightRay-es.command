#!/bin/bash
# CopyLightRay para macOS: el mismo menú que el menú de consola de CopyLightRay.exe de Windows.
# Licencia MIT (c) 2026 Refection Engineer - ver LICENSE. Incluye/usa rclone (MIT) - ver rclone-COPYING.txt.
# Doble clic lo abre en Terminal. Escrito para el bash 3.2 que trae macOS:
# nada de declare -A, ${x,,}, mapfile ni read -i.

RCLONE_VERSION="1.75.2"
APP_NAME="CopyLightRay"
APP_VERSION="2.33"
APP_AUTHOR="Refection Engineer"
APP_CREATOR="Nicolas el Grande"
APP_CONTACT="refection.engineer@gmail.com"
# Datos para aportar (USDT). Vacío o [COMPLETAR] = no se muestra. No inventar direcciones.
DONATE_BINANCE_PAY_ID="[COMPLETAR]"
DONATE_USDT_TRC20="TDd7rYKZcvAmnV8zPzWMAhm1TF1NuLzfJi"
DONATE_USDT_BEP20="0x25cba0967e2fff5264137c368ed2aca0f4cd1997"
SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd)"

C_CYAN=$'\033[36m'; C_YELLOW=$'\033[33m'; C_GREEN=$'\033[32m'; C_RED=$'\033[31m'; C_OFF=$'\033[0m'

ok()    { printf '  %sOK  %s%s\n' "$C_GREEN" "$1" "$C_OFF"; }
warn()  { printf '  %s!!  %s%s\n' "$C_YELLOW" "$1" "$C_OFF"; }
err()   { printf '  %sXX  %s%s\n' "$C_RED" "$1" "$C_OFF"; }
title() { printf '\n  %s%s%s\n' "$C_YELLOW" "$1" "$C_OFF"; }

# ------------------------------------------------------------------ idioma
# Este archivo es la versión en castellano (CopyLightRay-es.command). build-mac.py genera la versión
# en inglés (CopyLightRay.command, la que se abre por defecto) cambiando los textos y SCRIPT_LANG.
SCRIPT_LANG="es"
LANG_FILE="$HOME/Library/Application Support/CopyLightRay/idioma"
lang_script() { if [ "$1" = "es" ]; then printf '%s' "$SCRIPT_DIR/CopyLightRay-es.command"; else printf '%s' "$SCRIPT_DIR/CopyLightRay.command"; fi; }
if [ -z "$COPYLIGHTRAY_LANG_SWITCHED" ]; then
    want="en"; [ -f "$LANG_FILE" ] && [ "$(cat "$LANG_FILE" 2>/dev/null)" = "es" ] && want="es"
    if [ "$want" != "$SCRIPT_LANG" ] && [ -f "$(lang_script "$want")" ]; then
        COPYLIGHTRAY_LANG_SWITCHED=1 exec /bin/bash "$(lang_script "$want")" "$@"
    fi
fi

# CopyLightRay.command --licencias: muestra las licencias y sale (no hace falta administrador)
if [ "$1" = "--licencias" ]; then
    for f in AVISO-LEGAL.txt LICENSE rclone-COPYING.txt; do [ -f "$SCRIPT_DIR/$f" ] && cat "$SCRIPT_DIR/$f" && echo; done
    exit 0
fi

# ------------------------------------------------------------------ administrador

if [ "$(id -u)" -ne 0 ] && [ -z "$RCLONE_MENU_NO_SUDO" ]; then
    clear 2>/dev/null
    warn "Este programa necesita ejecutarse como ADMINISTRADOR."
    echo "  Escribí la contraseña de tu Mac (no se ve mientras la escribís)."
    echo
    # Como root, HOME pasaría a /var/root: se le pasa la config del usuario.
    conf="${RCLONE_CONFIG:-$HOME/.config/rclone/rclone.conf}"
    [ -f "$SCRIPT_DIR/rclone.conf" ] && conf="$SCRIPT_DIR/rclone.conf"
    sudo /usr/bin/env RCLONE_CONFIG="$conf" COPYLIGHTRAY_LANG_SWITCHED=1 /bin/bash "$0" "$@"
    rc=$?
    if [ $rc -ne 0 ]; then
        err "No se pudo obtener permiso de administrador (o el programa terminó con error $rc)."
        printf '  Presioná Enter para cerrar...'; read -r _
    fi
    exit $rc
fi

REAL_USER="${SUDO_USER:-$(id -un)}"
REAL_HOME="$(dscl . -read "/Users/$REAL_USER" NFSHomeDirectory 2>/dev/null | awk '{print $2}')"
[ -z "$REAL_HOME" ] && REAL_HOME="$HOME"
[ -z "$RCLONE_CONFIG" ] && RCLONE_CONFIG="$REAL_HOME/.config/rclone/rclone.conf"
# Si hay un rclone.conf junto al programa, se usa ese (modo portátil).
[ -f "$SCRIPT_DIR/rclone.conf" ] && RCLONE_CONFIG="$SCRIPT_DIR/rclone.conf"
export RCLONE_CONFIG

# Mientras corre rclone, Ctrl+C lo corta a él pero no al menú.
trap ':' INT

is_sudo() { [ "$(id -u)" -eq 0 ] && [ -n "$SUDO_USER" ]; }
as_user() { if is_sudo; then sudo -u "$SUDO_USER" "$@"; else "$@"; fi; }

# Lo que root crea en la carpeta del usuario se le devuelve al usuario,
# si no después no puede abrir su propia config sin sudo.
give_back() {
    is_sudo || return 0
    local p
    for p in "$@"; do
        case "$p" in "$REAL_HOME"/*|"$SCRIPT_DIR"/*) ;; *) continue ;; esac
        [ -e "$p" ] && [ "$(stat -f %u "$p" 2>/dev/null)" = "0" ] && chown "$SUDO_USER" "$p"
    done
    return 0
}
fix_config() { give_back "$REAL_HOME/.config" "$(dirname "$RCLONE_CONFIG")" "$RCLONE_CONFIG"; }

# ------------------------------------------------------------------ preguntas

ANS=""
ask() {
    if [ -n "$2" ]; then printf '  %s [%s]: ' "$1" "$2"; else printf '  %s: ' "$1"; fi
    IFS= read -r ANS || { echo; exit 0; }
    ANS="${ANS#"${ANS%%[![:space:]]*}"}"
    ANS="${ANS%"${ANS##*[![:space:]]}"}"
    [ -z "$ANS" ] && ANS="$2"
    return 0
}

ask_required() {
    while true; do
        ask "$1" ""
        [ -n "$ANS" ] && return 0
        warn "Este dato es obligatorio."
    done
}

# ask_yes_no "pregunta" s|n  -> 0 = sí
ask_yes_no() {
    local hint="(s/N)"; [ "$2" = "s" ] && hint="(S/n)"
    while true; do
        ask "$1 $hint" ""
        case "$(printf '%s' "$ANS" | tr '[:upper:]' '[:lower:]')" in
            "") [ "$2" = "s" ]; return ;;
            s|si|sí|y) return 0 ;;
            n|no) return 1 ;;
        esac
    done
}

ask_password() {
    printf '  %s: ' "$1"
    IFS= read -rs ANS || ANS=""
    echo
}

pause() {
    echo
    printf '  Presioná Enter para volver al menú...'
    read -r _ || exit 0
}

header() {
    local who="Usuario normal"; [ "$(id -u)" -eq 0 ] && who="Administrador"
    clear 2>/dev/null
    printf '%s' "$C_CYAN"
    echo "  =============================================================="
    echo "    COPYLIGHTRAY $APP_VERSION   |   rclone v$RCLONE_VERSION   |   $who"
    echo "  =============================================================="
    printf '%s' "$C_OFF"
}

# MODE = 1 por defecto, 2 guiada; devuelve 1 si eligió volver.
MODE=0
choose_mode() {
    echo "  Configuración:"
    echo "    1) ${1:-Por defecto  (recomendada, muestra el progreso)}"
    echo "    2) ${2:-Guiada      (te pregunto cada opción)}"
    echo "    0) Volver"
    while true; do
        ask "Elegí" "1"
        case "$ANS" in
            0) return 1 ;;
            1|2) MODE=$ANS; return 0 ;;
        esac
        warn "Opción inválida."
    done
}

# ------------------------------------------------------------------ rclone

RCLONE=""
APP_DIR="$REAL_HOME/Library/Application Support/CopyLightRay/$RCLONE_VERSION"
# lo que había preparado la versión anterior (RcloneMenu) también sirve
OLD_APP_DIR="$REAL_HOME/Library/Application Support/RcloneMenu/$RCLONE_VERSION"

find_rclone() {
    local c
    for c in "$RCLONE_BIN" "$SCRIPT_DIR/rclone" "$APP_DIR/rclone" "$OLD_APP_DIR/rclone" "${OLD_APP_DIR/RcloneMenu/CopiaRayo}/rclone"; do
        [ -n "$c" ] && [ -x "$c" ] && { RCLONE="$c"; return 0; }
    done
    for c in "$(command -v rclone 2>/dev/null)" /opt/homebrew/bin/rclone /usr/local/bin/rclone; do
        [ -n "$c" ] && [ -x "$c" ] && { RCLONE="$c"; return 0; }
    done
    download_rclone
}

# Baja el rclone oficial y lo verifica contra el SHA256SUMS publicado.
download_rclone() {
    local arch name base tmp expected actual
    case "$(uname -m)" in
        arm64) arch=arm64 ;;
        x86_64) arch=amd64 ;;
        *) err "Procesador no soportado: $(uname -m)"; return 1 ;;
    esac
    name="rclone-v$RCLONE_VERSION-osx-$arch"
    base="https://downloads.rclone.org/v$RCLONE_VERSION"
    header
    title "PRIMERA VEZ"
    echo "  No encontré rclone en esta Mac."
    echo "  Se puede descargar el oficial: $base/$name.zip (unos 25 MB)."
    ask_yes_no "¿Descargarlo ahora?" s || return 1
    tmp="$(mktemp -d)"
    curl -fL --progress-bar -o "$tmp/$name.zip" "$base/$name.zip" &&
        curl -fsSL -o "$tmp/SHA256SUMS" "$base/SHA256SUMS" || { err "No se pudo descargar. ¿Hay internet?"; rm -rf "$tmp"; return 1; }
    expected="$(grep " $name.zip\$" "$tmp/SHA256SUMS" | awk '{print $1}')"
    actual="$(shasum -a 256 "$tmp/$name.zip" | awk '{print $1}')"
    if [ -z "$expected" ] || [ "$expected" != "$actual" ]; then
        err "La descarga no coincide con el checksum oficial. No se instala."
        rm -rf "$tmp"; return 1
    fi
    unzip -q "$tmp/$name.zip" -d "$tmp" &&
        mkdir -p "$APP_DIR" &&
        cp "$tmp/$name/rclone" "$APP_DIR/rclone" &&
        chmod 755 "$APP_DIR/rclone" || { err "No se pudo instalar rclone."; rm -rf "$tmp"; return 1; }
    rm -rf "$tmp"
    xattr -d com.apple.quarantine "$APP_DIR/rclone" 2>/dev/null
    is_sudo && chown -R "$SUDO_USER" "$REAL_HOME/Library/Application Support/CopyLightRay"
    RCLONE="$APP_DIR/rclone"
    ok "rclone $RCLONE_VERSION instalado en $APP_DIR"
    return 0
}

run_rclone() {
    "$RCLONE" "$@"
    local rc=$?
    fix_config
    return $rc
}

result() {
    echo
    if [ "$1" -eq 0 ]; then ok "Terminó bien."
    else err "rclone terminó con código $1. Revisá los mensajes de arriba."; fi
}

# ARGS = comando a ejecutar
ARGS=()
execute() {
    local offer_save="$1" verb="$2" rc
    echo
    title "RESUMEN"
    echo "  Comando que se va a ejecutar:"
    printf '  %srclone' "$C_CYAN"; printf ' %q' "${ARGS[@]}"; printf '%s\n\n' "$C_OFF"
    ask_yes_no "¿Ejecutar ahora?" s || return 0
    run_rclone "${ARGS[@]}"; rc=$?
    result $rc
    if [ "$offer_save" = "si" ] && ask_yes_no "¿Guardar este comando junto al programa para repetirlo con doble clic?" n; then
        save_command "$verb"
    fi
    pause
}

# Siempre en la carpeta del programa, y portátil: busca rclone al lado del .command,
# después donde CopyLightRay (o RcloneMenu, versión anterior) lo instala en esa Mac, después en el sistema.
save_command() {
    local file="$SCRIPT_DIR/CopyLightRay-$1-$(date +%Y%m%d-%H%M).command"
    {
        echo '#!/bin/bash'
        echo "# Creado por CopyLightRay $APP_VERSION el $(date '+%Y-%m-%d %H:%M'). Doble clic para repetir la tarea."
        echo 'cd "$(dirname "$0")"'
        echo 'R="./rclone"'
        printf '[ -x "$R" ] || R="$HOME/Library/Application Support/CopyLightRay/%s/rclone"\n' "$RCLONE_VERSION"
        printf '[ -x "$R" ] || R="$HOME/Library/Application Support/RcloneMenu/%s/rclone"\n' "$RCLONE_VERSION"
        echo '[ -x "$R" ] || R="$(command -v rclone || echo /opt/homebrew/bin/rclone)"'
        echo '[ -x "$R" ] || { echo "No encuentro rclone. Abrí CopyLightRay.command una vez en esta Mac."; read -r -p "Enter para cerrar..." _; exit 1; }'
        if [ "$RCLONE_CONFIG" = "$SCRIPT_DIR/rclone.conf" ]; then
            echo 'export RCLONE_CONFIG="$(pwd)/rclone.conf"'
        else
            printf 'export RCLONE_CONFIG=%q\n' "$RCLONE_CONFIG"
        fi
        printf '"$R"'; printf ' %q' "${ARGS[@]}"; echo
        echo 'read -r -p "Presioná Enter para cerrar..." _'
    } > "$file" && chmod 755 "$file" || { err "No se pudo guardar $file"; return; }
    give_back "$file"
    ok "Guardado en $file"
}

# Separa "--a 1 --b 'con espacio'" en EXTRA, respetando comillas.
EXTRA=()
split_args() {
    EXTRA=()
    [ -z "$1" ] && return 0
    local a
    while IFS= read -r a; do
        [ -n "$a" ] && EXTRA+=("$a")
    done <<< "$(printf '%s\n' "$1" | xargs -n1 printf '%s\n' 2>/dev/null)"
}

FLAGS=()
add_value() { [ -n "$2" ] && [ "$2" != "$3" ] && FLAGS+=("$1" "$2"); return 0; }
has_flag() { local f; for f in "${FLAGS[@]}"; do [ "$f" = "$1" ] && return 0; done; return 1; }

add_log_file() {
    ask_yes_no "¿Guardar un registro (log) en un archivo?" n || return 0
    ask "Archivo de log" "$REAL_HOME/Desktop/rclone-$1-$(date +%Y%m%d-%H%M).log"
    FLAGS+=(--log-file "$ANS" --log-level INFO)
}

# ------------------------------------------------------------------ elegir origen / destino

REMOTES=()
list_remotes() {
    REMOTES=()
    local line
    while IFS= read -r line; do
        case "$line" in *:) REMOTES+=("${line%:}") ;; esac
    done <<< "$("$RCLONE" listremotes 2>/dev/null)"
}

LOC=""
pick_location() {
    local i op
    while true; do
        title "$1"
        list_remotes
        i=0
        while [ $i -lt ${#REMOTES[@]} ]; do
            printf '   %2d) %s:\n' $((i + 1)) "${REMOTES[$i]}"
            i=$((i + 1))
        done
        echo "    L) Carpeta o archivo de esta Mac"
        echo "    N) Crear una conexión nueva"
        echo "    0) Cancelar"
        if [ ${#REMOTES[@]} -eq 0 ]; then ask "Elegí" "L"; else ask "Elegí" ""; fi
        op="$(printf '%s' "$ANS" | tr '[:lower:]' '[:upper:]')"
        case "$op" in
            0) return 1 ;;
            L) pick_local "$1"; return ;;
            N) create_remote; continue ;;
        esac
        if [[ "$op" =~ ^[0-9]+$ ]] && [ "$op" -ge 1 ] && [ "$op" -le ${#REMOTES[@]} ]; then
            pick_remote_path "${REMOTES[$((op - 1))]}"
            return 0
        fi
        warn "Opción inválida."
    done
}

pick_remote_path() {
    echo "  Escribí la ruta dentro de $1:  (ej: videos/2026)"
    echo "  Enter = raíz   |   ? = ver carpetas   |   ?ruta = ver carpetas de esa ruta"
    while true; do
        ask "Ruta en $1:" ""
        case "$ANS" in
            \?*) run_rclone lsd "$1:${ANS#\?}" ;;
            *) LOC="$1:$ANS"; return 0 ;;
        esac
    done
}

pick_local() {
    echo "  Escribí la ruta, o arrastrá la carpeta a esta ventana, o Enter para elegirla en Finder."
    ask "Ruta local" ""
    if [ -n "$ANS" ]; then
        LOC="$ANS"
        # Arrastrar desde Finder pega la ruta con comillas o con '\ ' en los espacios.
        case "$LOC" in \'*\'|\"*\") LOC="${LOC:1:${#LOC}-2}" ;; esac
        LOC="$(printf '%s' "$LOC" | sed 's/\\\(.\)/\1/g')"
        case "$LOC" in "~") LOC="$REAL_HOME" ;; "~/"*) LOC="$REAL_HOME/${LOC#\~/}" ;; esac
        return 0
    fi
    LOC="$(as_user osascript -e "POSIX path of (choose folder with prompt \"CopyLightRay - elegí la carpeta de $(printf '%s' "$1" | tr '[:upper:]' '[:lower:]')\")" 2>/dev/null)"
    if [ -n "$LOC" ]; then
        echo "  -> $LOC"
        return 0
    fi
    warn "No se eligió carpeta."
    return 1
}

# ------------------------------------------------------------------ operaciones

run_transfer() {
    local verb="$1" src dst
    header
    title "$2"
    choose_mode || return
    FLAGS=()
    if [ "$MODE" = "1" ]; then
        FLAGS=(-P)
    else
        ask_yes_no "¿Simular primero sin copiar nada? (dry-run)" n && FLAGS+=(--dry-run)
        ask "Transferencias simultáneas" "4"; add_value --transfers "$ANS" 4
        ask "Límite de velocidad (ej: 10M = 10 MB/s; Enter = sin límite)" ""; add_value --bwlimit "$ANS"
        ask "Solo incluir archivos que coincidan (ej: *.mp4; Enter = todos)" ""; add_value --include "$ANS"
        ask "Excluir archivos que coincidan (ej: *.tmp; Enter = ninguno)" ""; add_value --exclude "$ANS"
        ask "Solo modificados en los últimos... (ej: 7d, 12h; Enter = todos)" ""; add_value --max-age "$ANS"
        ask_yes_no "¿No pisar archivos que en el destino sean más nuevos? (--update)" n && FLAGS+=(--update)
        ask_yes_no "¿Comparar por checksum en vez de fecha y tamaño? (más lento)" n && FLAGS+=(--checksum)
        ask "Reintentos si algo falla" "3"; add_value --retries "$ANS" 3
        ask_yes_no "¿Mostrar el detalle de cada archivo? (-v)" n && FLAGS+=(-v)
        add_log_file "$verb"
        ask "Opciones extra de rclone (avanzado; Enter = ninguna)" ""; split_args "$ANS"
        FLAGS+=("${EXTRA[@]}" -P)
    fi
    pick_location "ORIGEN" || return; src="$LOC"
    pick_location "DESTINO" || return; dst="$LOC"
    ARGS=("$verb" "$src" "$dst" "${FLAGS[@]}")
    if ! has_flag --dry-run; then
        [ "$verb" = "sync" ] && warn "CLONAR borra del destino todo lo que no esté en el origen."
        [ "$verb" = "move" ] && warn "MOVER borra los archivos del origen después de copiarlos."
    fi
    execute si "$verb"
}

run_check() {
    local src dst
    header
    title "VERIFICAR"
    choose_mode || return
    FLAGS=()
    if [ "$MODE" = "2" ]; then
        ask_yes_no "¿Solo revisar que lo del origen esté en el destino? (--one-way)" s && FLAGS+=(--one-way)
        if ask_yes_no "¿Comparar el contenido descargándolo? (para FTP, que no tiene checksums)" n; then
            FLAGS+=(--download)
        elif ask_yes_no "¿Comparar solo por tamaño? (rápido)" n; then
            FLAGS+=(--size-only)
        fi
        ask "Solo incluir (ej: *.mp4; Enter = todos)" ""; add_value --include "$ANS"
        ask "Excluir (ej: *.tmp; Enter = ninguno)" ""; add_value --exclude "$ANS"
        add_log_file check
        ask "Opciones extra de rclone (avanzado; Enter = ninguna)" ""; split_args "$ANS"
        FLAGS+=("${EXTRA[@]}")
    fi
    FLAGS+=(-P)
    pick_location "ORIGEN" || return; src="$LOC"
    pick_location "DESTINO" || return; dst="$LOC"
    ARGS=(check "$src" "$dst" "${FLAGS[@]}")
    execute si check
}

run_list() {
    local cmd=lsl kind
    header
    title "LISTAR CONTENIDO"
    choose_mode || return
    FLAGS=()
    if [ "$MODE" = "1" ]; then
        FLAGS=(--max-depth 1)
    else
        echo "    1) Archivos con tamaño y fecha"
        echo "    2) Solo carpetas"
        echo "    3) Árbol"
        ask "Qué mostrar" "1"; kind="$ANS"
        [ "$kind" = "2" ] && cmd=lsd
        [ "$kind" = "3" ] && cmd=tree
        if [ "$kind" != "2" ] && ! ask_yes_no "¿Incluir subcarpetas?" n; then FLAGS+=(--max-depth 1); fi
        ask "Solo incluir (ej: *.mp4; Enter = todos)" ""; add_value --include "$ANS"
    fi
    pick_location "QUÉ LISTAR" || return
    ARGS=("$cmd" "$LOC" "${FLAGS[@]}")
    execute no "$cmd"
}

run_size() {
    header
    title "VER TAMAÑO"
    pick_location "QUÉ MEDIR" || return
    ARGS=(size "$LOC")
    execute no size
}

run_web_gui() {
    local pass
    header
    title "INTERFAZ WEB"
    echo "  Se abre rclone en el navegador. La primera vez descarga la interfaz desde GitHub."
    echo "  Para cerrarla y volver al menú: Ctrl+C en esta ventana."
    ask_yes_no "¿Abrir?" s || return
    pass="$(LC_ALL=C tr -dc 'A-Za-z0-9' < /dev/urandom | head -c 16)"
    echo
    echo "  Dirección:   http://localhost:5572/"
    echo "  Usuario:     admin"
    echo "  Contraseña:  $pass"
    echo
    # El navegador se abre como el usuario, no como root.
    ( sleep 3; as_user open "http://localhost:5572/" ) &
    run_rclone rcd --rc-web-gui --rc-web-gui-no-open-browser --rc-addr localhost:5572 --rc-user admin --rc-pass "$pass"
    pause
}

run_free_command() {
    header
    title "COMANDO LIBRE"
    echo "  Escribí los argumentos tal como en la Terminal, sin la palabra rclone."
    echo "  Ejemplo:  copy ~/Movies FZ:/subidas -P --transfers 8"
    echo "  Ayuda:    help   |   help flags   |   copy --help"
    echo
    printf '  rclone '
    IFS= read -r line || return
    [ -z "$line" ] && return
    split_args "$line"
    ARGS=("${EXTRA[@]}")
    # ~ apunta al usuario, no a root
    local i=0
    while [ $i -lt ${#ARGS[@]} ]; do
        case "${ARGS[$i]}" in "~") ARGS[$i]="$REAL_HOME" ;; "~/"*) ARGS[$i]="$REAL_HOME/${ARGS[$i]#\~/}" ;; esac
        i=$((i + 1))
    done
    run_rclone "${ARGS[@]}"
    result $?
    ask_yes_no "¿Guardar este comando junto al programa para repetirlo?" n && save_command libre
    pause
}

# ------------------------------------------------------------------ conexiones

show_remotes() {
    header
    title "CONEXIONES CONFIGURADAS"
    run_rclone listremotes --long
    echo
    echo "  Archivo de configuración:"
    run_rclone config file
    echo
    if [ -f "$SCRIPT_DIR/rclone.conf" ]; then
        ok "Modo portátil activo: se usa el rclone.conf que está junto al programa."
        pause
        return
    fi
    echo "  P) Modo portátil: copiar la configuración junto al programa"
    echo "     (para llevarte la carpeta con las conexiones a otra Mac)"
    echo "  Enter) Volver"
    ask "Opción" ""
    [ "$ANS" = "P" ] || [ "$ANS" = "p" ] || return
    if [ ! -f "$RCLONE_CONFIG" ]; then err "No encontré el archivo de configuración actual."; pause; return; fi
    cp "$RCLONE_CONFIG" "$SCRIPT_DIR/rclone.conf" || { pause; return; }
    RCLONE_CONFIG="$SCRIPT_DIR/rclone.conf"; export RCLONE_CONFIG
    give_back "$RCLONE_CONFIG"
    ok "Copiado a $RCLONE_CONFIG"
    warn "Ese archivo tiene las credenciales: no lo compartas."
    pause
}

# Traduce los errores más comunes de rclone a qué hacer.
explain_error() {
    local l; l="$(printf '%s' "$1" | tr '[:upper:]' '[:lower:]')"
    case "$l" in
        *invalidaccesskeyid*) echo "La Access Key no existe en AWS (se borró o se rotó). Cargá una nueva." ;;
        *signaturedoesnotmatch*) echo "La Secret Access Key es incorrecta." ;;
        *accessdenied*|*"statuscode: 403"*)
            echo "Las credenciales no tienen permiso para listar. Si la clave es de un solo bucket, usá $2:nombre-del-bucket." ;;
        *"anonymous login limit"*|*"too many"*|*" 421 "*)
            echo "El servidor no acepta más conexiones: cerrá otras sesiones o reiniciá el servidor FTP." ;;
        *" 530 "*|*"login incorrect"*|*"authentication failed"*|*"unable to authenticate"*) echo "Usuario o contraseña incorrectos." ;;
        *refused*) echo "El servidor no está escuchando en ese puerto: ¿está prendido? ¿es el puerto correcto?" ;;
        *"no such host"*) echo "No se encuentra el servidor: revisá el nombre." ;;
        *timeout*|*"timed out"*|*unreachable*|*"no route"*)
            echo "No se llega al servidor: revisá la IP, que estés en la misma red y el firewall." ;;
        *x509*|*certificate*) echo "Problema con el certificado TLS: editá la conexión y aceptá certificados autofirmados." ;;
        *"is it obscured"*) echo "La contraseña guardada está dañada o sin ofuscar: editá la conexión y volvé a escribirla." ;;
        *"didn't find section"*|*"not found in config"*) echo "La conexión no existe en el archivo de configuración." ;;
        *) echo "Error no reconocido; mirá el detalle de rclone." ;;
    esac
}

test_remotes() {
    local line name type prefix out errfile errs detail fails=0 items
    header
    title "PROBAR CONEXIONES"
    errfile="$(mktemp)"
    # "nombre:   tipo" de listremotes --long; no se usa config show para no mostrar claves.
    local list; list="$("$RCLONE" listremotes --long 2>/dev/null)"
    if [ -z "$list" ]; then warn "No hay conexiones configuradas. Creá una con la opción 8."; rm -f "$errfile"; pause; return; fi
    while IFS= read -r line; do
        [ -z "$line" ] && continue
        name="${line%%:*}"
        type="$(printf '%s' "${line#*:}" | tr -d '[:space:]')"
        prefix="$(printf '  %-16s%-8s ' "$name:" "$type")"
        printf '%sprobando...' "$prefix"
        out="$("$RCLONE" lsf "$name:" --max-depth 1 --contimeout 10s --timeout 20s --retries 1 --low-level-retries 1 2>"$errfile" < /dev/null)"
        if [ $? -eq 0 ]; then
            items=0; [ -n "$out" ] && items=$(printf '%s\n' "$out" | wc -l | tr -d ' ')
            printf '\r%s%sOK  (%s elementos en la raíz)%s\n' "$prefix" "$C_GREEN" "$items" "$C_OFF"
            continue
        fi
        fails=$((fails + 1))
        errs="$(cat "$errfile")"
        printf '\r%s%sFALLA      %s\n' "$prefix" "$C_RED" "$C_OFF"
        echo "      $(explain_error "$errs" "$name")"
        # última línea de error sin la fecha, el resumen final ni los ids de AWS que tapan el motivo
        detail="$(printf '%s\n' "$errs" | grep -v 'NOTICE: Failed to' | grep -v '^$' | tail -n 1 |
            sed -E 's/^[0-9]{4}\/[0-9]{2}\/[0-9]{2} [0-9:]{8} //; s/, (RequestID|HostID): [^,]*//g' | cut -c1-220)"
        [ -n "$detail" ] && echo "      rclone: $detail"
    done <<< "$list"
    rm -f "$errfile"
    fix_config
    echo
    if [ $fails -eq 0 ]; then ok "Todas las conexiones responden."
    else echo "  Para corregir una conexión: opción 11 (asistente) > e) Editar."; fi
    pause
}

KV=()
HAS_PASS=0
put() { [ -n "$2" ] && KV+=("$1" "$2"); return 0; }
put_pass() { [ -n "$2" ] && { KV+=("$1" "$2"); HAS_PASS=1; }; return 0; }

ask_remote_name() {
    local n=1 r taken
    list_remotes
    while true; do
        taken=0; for r in "${REMOTES[@]}"; do [ "$r" = "$1$n" ] && taken=1; done
        [ $taken -eq 0 ] && break
        n=$((n + 1))
    done
    while true; do
        ask "Nombre para esta conexión (letras, números, - o _)" "$1$n"
        if ! [[ "$ANS" =~ ^[A-Za-z0-9_][A-Za-z0-9_.-]*$ ]]; then
            warn "Usá solo letras, números, guion, punto o guion bajo."; continue
        fi
        taken=0; for r in "${REMOTES[@]}"; do [ "$r" = "$ANS" ] && taken=1; done
        [ $taken -eq 1 ] && { warn "Ya existe una conexión '$ANS'. Elegí otro nombre."; continue; }
        return 0
    done
}

create_remote() {
    local type name guided=0 sec aws v rc
    header
    title "CONEXIÓN NUEVA"
    echo "    1) FTP"
    echo "    2) SFTP (SSH)"
    echo "    3) SMB (carpeta compartida de Windows / NAS)"
    echo "    4) Amazon S3 o compatible (MinIO, Wasabi, R2...)"
    echo "    5) WebDAV (Nextcloud, ownCloud...)"
    echo "    6) Otro tipo (Google Drive, OneDrive, Dropbox...: asistente de rclone)"
    echo "    0) Volver"
    ask "Tipo" ""
    case "$ANS" in
        1) type=ftp ;; 2) type=sftp ;; 3) type=smb ;; 4) type=s3 ;; 5) type=webdav ;;
        6) run_rclone config; return ;;
        0|"") return ;;
        *) warn "Opción inválida."; return ;;
    esac
    choose_mode "Por defecto  (solo servidor y usuario, sin contraseña)" "Guiada      (contraseña, puerto, seguridad...)" || return
    [ "$MODE" = "2" ] && guided=1
    ask_remote_name "$type"; name="$ANS"

    KV=(); HAS_PASS=0
    case "$type" in
        ftp)
            ask_required "Servidor (ej: ftp.miempresa.com o 192.168.0.10)"; put host "$ANS"
            ask "Usuario" "anonymous"; put user "$ANS"
            if [ $guided -eq 1 ]; then
                ask "Puerto" "21"; put port "$ANS"
                ask_password "Contraseña (Enter = sin contraseña)"; put_pass pass "$ANS"
                echo "    Seguridad:  1) Ninguna   2) FTPES (TLS explícito)   3) FTPS (TLS implícito)"
                ask "Elegí" "1"; sec="$ANS"
                [ "$sec" = "2" ] && put explicit_tls true
                [ "$sec" = "3" ] && put tls true
                if [ "$sec" = "2" ] || [ "$sec" = "3" ]; then
                    ask_yes_no "¿Aceptar certificados autofirmados o inválidos?" n && put no_check_certificate true
                fi
                ask "Conexiones simultáneas máximas (Enter = sin límite)" ""; put concurrency "$ANS"
                ask_yes_no "¿Desactivar EPSV? (solo si un servidor viejo se cuelga al listar)" n && put disable_epsv true
            fi
            # El FTP de rclone falla si no hay pass ("is it obscured?"): sin contraseña se guarda una vacía ofuscada.
            [ $HAS_PASS -eq 0 ] && { KV+=(pass ""); HAS_PASS=1; }
            ;;
        sftp)
            ask_required "Servidor"; put host "$ANS"
            ask "Usuario" "$REAL_USER"; put user "$ANS"
            if [ $guided -eq 1 ]; then
                ask "Puerto" "22"; put port "$ANS"
                ask_password "Contraseña (Enter = usar clave SSH)"; put_pass pass "$ANS"
                ask "Archivo de clave privada (Enter = ninguno / agente SSH)" ""; put key_file "$ANS"
            fi
            ;;
        smb)
            ask_required "Servidor (nombre o IP)"; put host "$ANS"
            ask "Usuario" "$REAL_USER"; put user "$ANS"
            if [ $guided -eq 1 ]; then
                ask_password "Contraseña (Enter = sin contraseña)"; put_pass pass "$ANS"
                ask "Dominio" "WORKGROUP"; put domain "$ANS"
                ask "Puerto" "445"; put port "$ANS"
            fi
            ;;
        s3)
            if [ $guided -eq 0 ]; then
                # Sin claves: usa las credenciales de AWS del equipo (variables de entorno o ~/.aws).
                put provider AWS; put env_auth true
                ask "Región" "us-east-1"; put region "$ANS"
            else
                echo "    Proveedor:  1) Amazon AWS   2) Otro compatible (MinIO, Wasabi, R2...)"
                ask "Elegí" "1"; aws=1; [ "$ANS" = "2" ] && aws=0
                if [ $aws -eq 1 ]; then put provider AWS; else put provider Other; fi
                ask "Access Key ID (Enter = usar credenciales del equipo)" ""
                if [ -z "$ANS" ]; then put env_auth true
                else
                    put access_key_id "$ANS"
                    ask_password "Secret Access Key"; put secret_access_key "$ANS"
                fi
                ask "Región" "us-east-1"; put region "$ANS"
                [ $aws -eq 0 ] && { ask_required "Endpoint (ej: https://s3.wasabisys.com)"; put endpoint "$ANS"; }
            fi
            ;;
        webdav)
            ask_required "URL (ej: https://nube.miempresa.com/remote.php/dav/files/usuario)"; put url "$ANS"
            if [ $guided -eq 0 ]; then put vendor other
            else
                echo "    Servidor:  1) Otro   2) Nextcloud   3) ownCloud   4) SharePoint"
                ask "Elegí" "1"
                case "$ANS" in 2) v=nextcloud ;; 3) v=owncloud ;; 4) v=sharepoint ;; *) v=other ;; esac
                put vendor "$v"
                ask "Usuario (Enter = ninguno)" ""; put user "$ANS"
                ask_password "Contraseña (Enter = sin contraseña)"; put_pass pass "$ANS"
            fi
            ;;
    esac

    ARGS=(config create "$name" "$type" "${KV[@]}")
    [ $HAS_PASS -eq 1 ] && ARGS+=(--obscure)
    echo
    echo "  Creando la conexión '$name'..."
    run_rclone "${ARGS[@]}" > /dev/null; rc=$?
    if [ $rc -ne 0 ]; then err "rclone no pudo crear la conexión (código $rc)."; return; fi
    ok "Conexión '$name:' creada."
    if ask_yes_no "¿Probar la conexión ahora?" s; then
        if run_rclone lsd "$name:" --contimeout 15s --timeout 30s --retries 1 --low-level-retries 1; then
            ok "La conexión funciona."
        else
            err "Falló la prueba. Revisá los datos con la opción 11 (asistente) o borrala y creala de nuevo."
        fi
    fi
}

# ------------------------------------------------------------------ sincronizar en los dos sentidos

BISYNC_DIR="$REAL_HOME/Library/Application Support/CopyLightRay/bisync"

# rclone nombra los listados con las dos rutas completas, cambiando ':' '/' '\' y espacios por '_'
bisync_clean() { local p="${1%/}"; p="${p//:/_}"; p="${p//\//_}"; p="${p//\\/_}"; printf '%s' "${p// /_}"; }
bisync_name() { printf '%s..%s' "$(bisync_clean "$1")" "$(bisync_clean "$2")"; }

bisync_known() {
    local n; n="$(bisync_name "$1" "$2")"
    [ -f "$BISYNC_DIR/$n.path1.lst" ] && [ -f "$BISYNC_DIR/$n.path2.lst" ] && return 0
    [ -f "$BISYNC_DIR/pares.txt" ] && grep -qxF "$1"$'\t'"$2" "$BISYNC_DIR/pares.txt"
}

run_bisync() {
    local src dst rc resync="" first=0
    header
    title "SINCRONIZAR (BIDIRECCIONAL)"
    echo "  Mantiene iguales las dos carpetas: los cambios de cada lado pasan al otro (también los borrados)."
    echo "  Si un archivo cambió en los dos lados, gana el más nuevo y el otro queda como archivo.conflict1."
    echo
    choose_mode || return
    FLAGS=()
    if [ "$MODE" = "2" ]; then
        ask_yes_no "¿Simular primero sin cambiar nada? (dry-run)" n && FLAGS+=(--dry-run)
        ask "Transferencias simultáneas" "4"; add_value --transfers "$ANS" 4
        ask "Solo incluir (ej: *.jpg; Enter = todos)" ""; add_value --include "$ANS"
        ask "Excluir (ej: *.tmp; Enter = ninguno)" ""; add_value --exclude "$ANS"
        ask_yes_no "¿Control de acceso? (solo arranca si hay un archivo RCLONE_TEST en los dos lados)" n && FLAGS+=(--check-access)
        add_log_file bisync
        ask "Opciones extra de rclone (avanzado; Enter = ninguna)" ""; split_args "$ANS"
        FLAGS+=("${EXTRA[@]}")
    fi
    pick_location "ORIGEN" || return; src="$LOC"
    pick_location "DESTINO" || return; dst="$LOC"
    mkdir -p "$BISYNC_DIR"; give_back "$REAL_HOME/Library/Application Support/CopyLightRay" "$BISYNC_DIR"
    ARGS=(bisync "$src" "$dst" --workdir "$BISYNC_DIR" --resilient --recover --conflict-resolve newer
          --conflict-loser num --max-delete 50 --create-empty-src-dirs --max-lock 2m "${FLAGS[@]}" -P)
    local saved=("${ARGS[@]}")
    if ! bisync_known "$src" "$dst"; then
        first=1
        title "PRIMERA VEZ CON ESTAS CARPETAS"
        echo "  En esta primera pasada se juntan las dos carpetas: lo que está de un solo lado se copia al otro"
        echo "  y no se borra nada. Desde la próxima vez, los cambios y los borrados de cada lado pasan al otro."
        echo
        echo "  Si un archivo está en los dos lados y es distinto, ¿cuál se queda?"
        echo "    1) El más nuevo (recomendado)"
        echo "    2) El del ORIGEN   ($src)"
        echo "    3) El del DESTINO  ($dst)"
        echo "    0) Cancelar"
        ask "Elegí" "1"
        case "$ANS" in 0) return ;; 2) resync=path1 ;; 3) resync=path2 ;; *) resync=newer ;; esac
        ARGS+=(--resync --resync-mode "$resync")
    elif ! has_flag --dry-run; then
        warn "Los cambios y los BORRADOS de cada lado pasan al otro."
    fi
    # bloqueo que dejó una sincronización cortada: se quita si su proceso ya no existe
    local lck="$BISYNC_DIR/$(bisync_name "$src" "$dst").lck" pid
    if [ -f "$lck" ]; then
        pid="$(grep -o '"PID"[^0-9]*[0-9]*' "$lck" | grep -o '[0-9]*$')"
        if [ -z "$pid" ] || ! kill -0 "$pid" 2>/dev/null; then rm -f "$lck"; ok "Se quitó el bloqueo que había dejado una sincronización cortada."; fi
    fi
    has_flag --dry-run || run_rclone mkdir "$dst" 2>/dev/null   # bisync necesita que las dos carpetas existan
    echo
    title "RESUMEN"
    echo "  Comando que se va a ejecutar:"
    printf '  %srclone' "$C_CYAN"; printf ' %q' "${ARGS[@]}"; printf '%s\n\n' "$C_OFF"
    ask_yes_no "¿Ejecutar ahora?" s || return 0
    run_rclone "${ARGS[@]}"; rc=$?
    result $rc
    if [ $rc -eq 0 ] && [ $first -eq 1 ] && ! has_flag --dry-run; then
        printf '%s\t%s\n' "$src" "$dst" >> "$BISYNC_DIR/pares.txt"; give_back "$BISYNC_DIR/pares.txt"
    fi
    if ask_yes_no "¿Guardar este comando junto al programa para repetirlo con doble clic?" n; then
        ARGS=("${saved[@]}"); save_command bisync   # sin la primera pasada
    fi
    pause
}

# ------------------------------------------------------------------ licencias y apoyo

show_licenses() {
    header
    title "ACERCA DE Y LICENCIAS"
    echo "  $APP_NAME $APP_VERSION  ·  por $APP_AUTHOR"
    echo "  Copiá, respaldá y sincronizá a la velocidad de tu red  ·  USB  ·  Red  ·  FTP  ·  Nube"
    echo "  Creado por: $APP_CREATOR ($APP_AUTHOR)"
    echo "  Contacto: $APP_CONTACT"
    echo
    for f in AVISO-LEGAL.txt LICENSE rclone-COPYING.txt; do
        if [ -f "$SCRIPT_DIR/$f" ]; then sed 's/^/  /' "$SCRIPT_DIR/$f"; echo; else warn "Falta $f junto al programa."; fi
    done
    pause
}

donate_line() { case "$2" in ""|*"[COMPLETAR]"*) return 1 ;; esac; printf '  %-38s %s\n' "$1" "$2"; }

show_support() {
    local any=0
    header
    title "APOYAR COPYLIGHTRAY"
    echo "  Es gratis y lo va a seguir siendo. Si te ahorró tiempo, cualquier aporte nos ayuda a seguir"
    echo "  creciendo y formándonos como profesionales y emprendedores. Si no te sirvió, no pasa nada:"
    echo "  para eso estamos."
    echo
    donate_line "Binance Pay ID:" "$DONATE_BINANCE_PAY_ID" && any=1
    donate_line "USDT · red TRC20 (Tron):" "$DONATE_USDT_TRC20" && any=1
    donate_line "USDT · red BEP20 (BNB Smart Chain):" "$DONATE_USDT_BEP20" && any=1
    if [ $any -eq 1 ]; then echo; warn "Revisá bien la red antes de enviar: TRC20 y BEP20 no son lo mismo."
    else echo "  Los datos para aportar se van a publicar pronto."; fi
    pause
}

# ------------------------------------------------------------------ menú principal

find_rclone || { err "Sin rclone no se puede seguir."; pause; exit 1; }

# Aviso legal: se acepta una sola vez
LEGAL_MARK="$REAL_HOME/Library/Application Support/CopyLightRay/aviso-legal-aceptado"
if [ "$(cat "$LEGAL_MARK" 2>/dev/null)" != "1" ]; then
    header
    [ -f "$SCRIPT_DIR/AVISO-LEGAL.txt" ] && sed 's/^/  /' "$SCRIPT_DIR/AVISO-LEGAL.txt"
    echo
    ask_yes_no "¿Leíste el aviso legal y lo aceptás?" n || exit 0
    mkdir -p "$(dirname "$LEGAL_MARK")" && echo 1 > "$LEGAL_MARK"
    give_back "$REAL_HOME/Library/Application Support/CopyLightRay" "$LEGAL_MARK"
fi

# ------------------------------------------------------------------ versiones nuevas
# Como en Windows: una vez por día (si el usuario lo permite) se baja de GitHub un manifiesto chico y su
# firma, y solo se cree si la firma es válida con la clave pública de Refection Engineer. No se instala nada.
UPDATE_PREF="$REAL_HOME/Library/Application Support/CopyLightRay/actualizaciones"
UPDATE_URL="https://github.com/refection/CopyLightRay/releases/latest/download/copylightray-update.json"
UPDATE_NOTICE=""
check_updates() {
    local pref last now tmp
    pref="$(sed -n 's/^auto=//p' "$UPDATE_PREF" 2>/dev/null)"
    if [ -z "$pref" ]; then
        header
        echo "  ¿Querés que CopyLightRay te avise cuando haya una versión nueva?"
        echo "  Una vez por día consulta un archivo chico y firmado en GitHub. No se envía nada"
        echo "  sobre vos ni tu Mac, y nada se instala solo: solo aparece un aviso con el enlace."
        echo
        if ask_yes_no "¿Avisarme de versiones nuevas?" s; then pref="si"; else pref="no"; fi
        mkdir -p "$(dirname "$UPDATE_PREF")" && printf 'auto=%s\n' "$pref" > "$UPDATE_PREF"
        give_back "$REAL_HOME/Library/Application Support/CopyLightRay" "$UPDATE_PREF"
    fi
    [ "$pref" = "si" ] || return 0
    command -v curl >/dev/null && command -v openssl >/dev/null || return 0
    last="$(sed -n 's/^ultima=//p' "$UPDATE_PREF" 2>/dev/null)"; now="$(date +%s)"
    [ -n "$last" ] && [ $((now - last)) -lt 72000 ] && return 0
    tmp="$(mktemp -d)" || return 0
    if curl -fsSL --max-time 10 -o "$tmp/m.json" "$UPDATE_URL" && curl -fsSL --max-time 10 -o "$tmp/m.sig" "$UPDATE_URL.sig"; then
        cat > "$tmp/pub.pem" <<'PUBKEY'
-----BEGIN PUBLIC KEY-----
MIIBojANBgkqhkiG9w0BAQEFAAOCAY8AMIIBigKCAYEAnR9kCGVH4zRiOh8HWtMR
kTc7MDL676nZz5XAO0IZSYrge+Jq4YaTL5Zy9hwV4SD+cJRffN4YxoM8bbHNABQ1
WS4NtIuXENHz1aOko/qTeKRtZa1CAyyPRPw38CUl8FBTpls5AW7fNR6kHlgyekZt
XDfkAUpz8+vnrm6jDKzAiwzLHUezVVxdPPTm9yUNtjvnH4ygm0Nb7LeprMSPY8ds
036GfmIndqqlXYZfp0LbzMAhwz/wNUxpLCMbnMr/XzGh8vBtpuQQAJJtZ/sVu7id
BaHK95MMk5i9tHeHepzEM7FU14QpSHC7ZE9gIkUzJfoadzLZfn0H+ChMLOLMpwlr
tuupqV8nISveKrJUnIUHX3dAjtwduyX+Mg7SNUwHxeYznfOc45tbfL75B/MFWKTY
MjOQTEV9+/dN4K8LgZCQdMBhU7MaHr164zzsTFNNOpW39uF/hRbtae/o9hraObZ4
RPDC8788k8rLPeKnIZ+mtNVUNpoCiguqlGisNA476wf/AgMBAAE=
-----END PUBLIC KEY-----
PUBKEY
        if openssl dgst -sha256 -verify "$tmp/pub.pem" -signature "$tmp/m.sig" "$tmp/m.json" >/dev/null 2>&1; then
            local v page
            v="$(sed -n 's/.*"version"[[:space:]]*:[[:space:]]*"\([0-9.]*\)".*/\1/p' "$tmp/m.json" | head -n 1)"
            page="$(sed -n 's/.*"page"[[:space:]]*:[[:space:]]*"\(https:\/\/github\.com\/refection\/CopyLightRay\/[^"]*\)".*/\1/p' "$tmp/m.json" | head -n 1)"
            [ -z "$page" ] && page="https://github.com/refection/CopyLightRay/releases"
            if [ -n "$v" ] && awk -v a="$v" -v b="$APP_VERSION" 'BEGIN { na = split(a, x, "."); nb = split(b, y, "."); n = na > nb ? na : nb; for (i = 1; i <= n; i++) { if ((x[i] + 0) > (y[i] + 0)) exit 0; if ((x[i] + 0) < (y[i] + 0)) exit 1 } exit 1 }'; then
                UPDATE_NOTICE="Hay una versión nueva: CopyLightRay $v (tenés la $APP_VERSION). Bajala de: $page"
            fi
        fi
        sed -i '' '/^ultima=/d' "$UPDATE_PREF" 2>/dev/null; echo "ultima=$now" >> "$UPDATE_PREF"
    fi
    rm -rf "$tmp"
}
check_updates

while true; do
    header
    [ -n "$UPDATE_NOTICE" ] && { warn "$UPDATE_NOTICE"; echo; }
    title "OPERACIONES"
    echo "    1) Copiar          origen -> destino (no borra nada)"
    echo "    2) Clonar (espejo) el destino queda IGUAL al origen (puede borrar)"
    echo "    3) Sincronizar     en los dos sentidos: los cambios de cada lado pasan al otro"
    echo "    4) Mover           copia y después borra del origen"
    echo "    5) Verificar       compara origen y destino"
    echo "    6) Listar contenido"
    echo "    7) Ver tamaño"
    title "CONEXIONES"
    echo "    8) Crear conexión nueva (FTP, SFTP, SMB, S3, WebDAV...)"
    echo "    9) Ver conexiones configuradas"
    echo "   10) Probar todas las conexiones (y ver por qué falla cada una)"
    echo "   11) Asistente completo de rclone (editar, borrar, otros tipos)"
    title "AVANZADO"
    echo "   12) Interfaz web de rclone (en el navegador)"
    echo "   13) Comando libre (escribís los argumentos de rclone)"
    title "COPYLIGHTRAY"
    echo "   14) Acerca de y licencias"
    echo "   15) Apoyar (opcional)"
    echo "   16) Language / Idioma: Español -> English"
    echo
    echo "    0) Salir"
    ask "Elegí una opción" ""
    case "$ANS" in
        1) run_transfer copy "COPIAR" ;;
        2) run_transfer sync "CLONAR (ESPEJO)" ;;
        3) run_bisync ;;
        4) run_transfer move "MOVER" ;;
        5) run_check ;;
        6) run_list ;;
        7) run_size ;;
        8) create_remote; pause ;;
        9) show_remotes ;;
        10) test_remotes ;;
        11) header; run_rclone config; pause ;;
        12) run_web_gui ;;
        13) run_free_command ;;
        14) show_licenses ;;
        15) show_support ;;
        16) # cambia de idioma, lo recuerda y abre el otro script
            nl="en"; [ "$SCRIPT_LANG" = "en" ] && nl="es"
            mkdir -p "$(dirname "$REAL_HOME/Library/Application Support/CopyLightRay/idioma")"
            echo "$nl" > "$REAL_HOME/Library/Application Support/CopyLightRay/idioma"
            give_back "$REAL_HOME/Library/Application Support/CopyLightRay" "$REAL_HOME/Library/Application Support/CopyLightRay/idioma"
            [ -f "$(lang_script "$nl")" ] && COPYLIGHTRAY_LANG_SWITCHED=1 exec /bin/bash "$(lang_script "$nl")"
            ;;
        0|"") exit 0 ;;
        *) warn "Opción inválida."; pause ;;
    esac
done