#!/bin/sh
# Easy C# Mod Loader for People Playground - installer for Linux and Steam Deck
#
#   curl -fsSL https://github.com/amigus0000/easy-csharp-mod-loader/releases/latest/download/install.sh | sh
#
#   sh install.sh              install, update or repair
#   sh install.sh uninstall    take everything out again (your mods stay)
#   sh install.sh status       show whether it is in place
#   ... --game "/path/to/People Playground"    if the game is not found by itself
#
# Needs only what every distribution has (sh, sed, awk, grep, tar) and curl or wget. No root.
# No library of the game is changed. Two lists that tell Unity what to load at the start get one entry each.

ADDRESS=${EASYMODLOADER_FROM:-https://github.com/amigus0000/easy-csharp-mod-loader/releases/latest/download}
DLL=EasyModLoader.Boot.dll
ENTRY='{"assemblyName":"EasyModLoader.Boot","nameSpace":"EasyModLoader","className":"Boot","methodName":"Init","loadTypes":1,"isUnityClass":false}'
# For the launch options in Steam. The game starts in any case, also when the loader has been deleted.
OPTION='sh -c '\''test -f EasyModLoader/install.sh && exec sh EasyModLoader/install.sh launch "$@"; exec "$@"'\'' - %command%'

case "${LC_ALL:-${LC_MESSAGES:-${LANG:-}}}" in ru*) RU=1 ;; *) RU= ;; esac
say() { if [ -n "$RU" ]; then printf '%s\n' "$2"; else printf '%s\n' "$1"; fi; } # say <English> <Russian>
fail() { if [ -n "$RU" ]; then printf 'Ошибка: %s\n' "$2" >&2; else printf 'Error: %s\n' "$1" >&2; fi; return 1; }

# ---- finding the game ----

data() { printf '%s' "$1/People Playground_Data"; }

steam_folders() {
    printf '%s\n' "$HOME/.local/share/Steam" "$HOME/.steam/steam" "$HOME/.steam/root" "$HOME/.steam/debian-installation" \
        "$HOME/.var/app/com.valvesoftware.Steam/.local/share/Steam" "$HOME/.var/app/com.valvesoftware.Steam/data/Steam" "$HOME/snap/steam/common/.local/share/Steam"
}

find_games() { # one per line, without repeats
    {
        [ -z "$HERE" ] || printf '%s\n' "$HERE/.."
        steam_folders | while IFS= read -r steam; do
            [ -d "$steam/steamapps" ] || continue
            printf '%s\n' "$steam/steamapps/common/People Playground"
            [ -f "$steam/steamapps/libraryfolders.vdf" ] || continue
            sed -n 's/^[[:space:]]*"path"[[:space:]]*"\(.*\)"[[:space:]]*$/\1/p' "$steam/steamapps/libraryfolders.vdf" |
                while IFS= read -r library; do printf '%s\n' "$library/steamapps/common/People Playground"; done
        done
    } | while IFS= read -r game; do
        [ -d "$(data "$game")" ] && (cd "$game" && pwd -P)
    done | awk '!seen[$0]++'
}

is_running() { # is a process started from this game folder?
    for exe in /proc/[0-9]*/exe; do
        case "$(readlink "$exe" 2>/dev/null)" in "$1"/*) return 0 ;; esac
    done
    return 1
}

# ---- the two lists ----

assemblies() { printf '%s' "$(data "$1")/ScriptingAssemblies.json"; }
starts() { printf '%s' "$(data "$1")/RuntimeInitializeOnLoads.json"; }
has_assembly() { grep -qF "\"$DLL\"" "$(assemblies "$1")" 2>/dev/null; }
has_start() { grep -qF "$ENTRY" "$(starts "$1")" 2>/dev/null; }

same_length() { # as many names as types?
    awk '{ names = substr($0, 1, index($0, "],\"types\":[")); types = substr($0, length(names) + 11)
           exit !(gsub(/,/, "", names) == gsub(/,/, "", types)) }' "$1"
}

lists_look_right() { # both files are one line of JSON; anything else is left alone
    [ "$(awk 'END { print NR }' "$(assemblies "$1")")" = 1 ] && [ "$(awk 'END { print NR }' "$(starts "$1")")" = 1 ] &&
        grep -q '^{"names":\[\("[^"]*",\{0,1\}\)*\],"types":\[[0-9,]*\]}$' "$(assemblies "$1")" &&
        grep -q '^{"root":\[.*\]}$' "$(starts "$1")" && same_length "$(assemblies "$1")"
}

replace() { # replace <file> <new content file>: in one step, keeping the permissions
    cp -p "$1" "$1.new" && cat "$2" > "$1.new" && mv -f "$1.new" "$1" && rm -f "$2"
}

without_newline() { awk '{ printf "%s", $0 }'; } # as the game ships them

add_entries() {
    list=$(assemblies "$1") hooks=$(starts "$1")
    if ! has_assembly "$1"; then
        sed "s/\],\"types\":\[\(.*\)\]}\$/,\"$DLL\"],\"types\":[\1,16]}/" "$list" | without_newline > "$list.tmp" &&
            same_length "$list.tmp" && grep -qF "\"$DLL\"" "$list.tmp" && replace "$list" "$list.tmp" || return 1
    fi
    if ! has_start "$1"; then
        sed "s/\]}\$/,$ENTRY]}/; s/\[,/[/" "$hooks" | without_newline > "$hooks.tmp" &&
            grep -qF "$ENTRY" "$hooks.tmp" && replace "$hooks" "$hooks.tmp" || return 1
    fi
}

remove_entries() { # remove_entries <game> <dll> <assembly name>
    list=$(assemblies "$1") hooks=$(starts "$1")
    if grep -qF "\"$2\"" "$list"; then
        awk -v dll="\"$2\"" '{
            cut = index($0, "],\"types\":["); names = substr($0, 11, cut - 11)
            types = substr($0, cut + 11); sub(/\]}$/, "", types)
            n = split(names, name, ","); split(types, type, ","); a = b = ""
            for (i = 1; i <= n; i++) if (name[i] != dll) { a = a (a == "" ? "" : ",") name[i]; b = b (b == "" ? "" : ",") type[i] }
            printf "{\"names\":[%s],\"types\":[%s]}", a, b
        }' "$list" > "$list.tmp" && replace "$list" "$list.tmp" || return 1
    fi
    if grep -qF "\"assemblyName\":\"$3\"" "$hooks"; then
        sed "s/{\"assemblyName\":\"$3\"[^}]*}//; s/,,/,/; s/\[,/[/; s/,\]/]/" "$hooks" | without_newline > "$hooks.tmp" && replace "$hooks" "$hooks.tmp" || return 1
    fi
}

# ---- what is where ----

versions() { # versions <EasyModLoader folder>: the finished ones, newest first
    for folder in "$1"/*/; do
        [ -f "$folder/complete" ] && basename "$folder"
    done | awk -F. '{ printf "%05d%05d%05d%05d %s\n", $1, $2, $3, $4, $0 }' | sort -r | cut -d' ' -f2
}

same() { [ "$(sha256sum < "$1")" = "$(sha256sum < "$2")" ]; } 2>/dev/null # not every system has cmp

is_complete() {
    [ -n "$(versions "$1/EasyModLoader")" ] && same "$1/EasyModLoader/$DLL" "$(data "$1")/Managed/$DLL" && has_assembly "$1" && has_start "$1"
}

check_game() {
    if [ -d "$1/MonoBleedingEdge" ]; then
        fail "$1 holds the Windows version of the game. In Steam open the game's Properties > Compatibility, choose \"Steam Linux Runtime\" or untick the box, let Steam download the Linux version and run this again." \
            "в папке $1 лежит Windows-версия игры. В Steam откройте Свойства игры > Совместимость, выберите «Steam Linux Runtime» или снимите галочку, дождитесь загрузки Linux-версии и запустите установку снова."
        return 1
    fi
    [ -w "$(data "$1")/Managed" ] || { fail "no permission to write to $1" "нет прав на запись в $1"; return 1; }
    { has_assembly "$1" && has_start "$1"; } || lists_look_right "$1" ||
        { fail "this version of the game is not supported yet, nothing was changed" "эта версия игры пока не поддерживается, ничего не изменено"; return 1; }
}

put_in_place() { # the running game may be using the old file, so the new one takes its place in one step
    managed=$(data "$1")/Managed
    if ! same "$1/EasyModLoader/$DLL" "$managed/$DLL"; then
        cp "$1/EasyModLoader/$DLL" "$managed/$DLL.new" && mv -f "$managed/$DLL.new" "$managed/$DLL" || return 1
    fi
    mkdir -p "$1/Mods" && add_entries "$1"
}

# ---- actions ----

get_package() { # get_package <folder>: unpacks the newest release into it
    say "Downloading..." "Скачиваю..."
    if command -v curl >/dev/null 2>&1; then curl -fL --retry 3 --progress-bar -o "$1/package" "$ADDRESS/EasyModLoader-linux.tar.gz"
    elif command -v wget >/dev/null 2>&1; then wget -q -O "$1/package" "$ADDRESS/EasyModLoader-linux.tar.gz"
    else fail "neither curl nor wget is installed" "нет ни curl, ни wget"; return 1; fi ||
        { fail "the download did not work, please try again later" "не удалось скачать, попробуйте позже"; return 1; }
    tar -xzf "$1/package" -C "$1" && [ -f "$1/EasyModLoader/$DLL" ] || fail "the downloaded file is damaged" "скачанный файл повреждён"
}

remove_old_loader() { # "C# Mod Loader for Linux", the one before this; its list of mods is kept
    [ -d "$1/LinuxLoader" ] || [ -f "$(data "$1")/Managed/PpgLinuxLoader.dll" ] || return 0
    if [ -f "$1/LinuxLoader/settings.json" ] && [ ! -f "$1/EasyModLoader/settings.json" ]; then
        awk '/"Enabled"/ { on = 1; print "{"; } on { line = $0; if (line ~ /\]/) { sub(/\],?.*/, "]", line); print line; print "}"; exit } print line }' "$1/LinuxLoader/settings.json" > "$1/EasyModLoader/settings.json"
        grep -q '"Enabled"' "$1/EasyModLoader/settings.json" || rm -f "$1/EasyModLoader/settings.json"
    fi
    remove_entries "$1" PpgLinuxLoader.dll PpgLinuxLoader || return 1
    rm -f "$(data "$1")/Managed/PpgLinuxLoader.dll" "$(data "$1")"/*.before-linuxloader
    rm -rf "$1/LinuxLoader"
    say "The old \"C# Mod Loader for Linux\" has been removed, your mods are still there." "Старый «C# Mod Loader for Linux» удалён, ваши моды на месте."
    OLD=1
}

install_into() { # install_into <game> <folder with EasyModLoader>
    check_game "$1" || return 1
    is_running "$1" && { fail "close the game first" "сначала закройте игру"; return 1; }
    before=$(versions "$1/EasyModLoader" | head -n1)
    mkdir -p "$1/EasyModLoader" && cp -R "$2/EasyModLoader/." "$1/EasyModLoader/" && chmod 755 "$1/EasyModLoader/install.sh" && rm -f "$1/EasyModLoader/bad.txt" &&
        remove_old_loader "$1" && put_in_place "$1" && is_complete "$1" ||
        { fail "could not write to $1 (is the disk full?)" "не удалось записать файлы в $1 (возможно, диск заполнен)"; return 1; }
    now=$(versions "$1/EasyModLoader" | head -n1)
    say "Easy C# Mod Loader $now is installed${before:+ (was: $before)}" "Easy C# Mod Loader $now установлен${before:+ (был: $before)}"
    say "  Game: $1" "  Игра: $1"
}

launch() { # from the launch options: puts the loader back if an update of the game has replaced the lists; never keeps the game from starting
    (
        unset LD_PRELOAD LD_LIBRARY_PATH # Steam's, meant for the game
        [ -d "$(data "$PWD")" ] && game=$PWD || game=$(cd "$HERE/.." && pwd -P)
        is_complete "$game" || { check_game "$game" && put_in_place "$game"; }
    ) </dev/null >/dev/null 2>&1
    exec "$@"
}

main() {
    HERE='' ACTION=install GAME='' OLD=''
    case "$0" in */install.sh|install.sh) HERE=$(cd "$(dirname "$0")" && pwd -P) ;; esac # empty when it comes through a pipe
    if [ "${1:-}" = launch ]; then shift; launch "$@"; fi
    while [ $# -gt 0 ]; do
        case "$1" in
            install|uninstall|status) ACTION=$1 ;;
            --game) GAME=${2:-}; [ $# -gt 1 ] && shift ;;
            -h|--help) sed -n '2,14p' "$0" | sed 's/^# \{0,1\}//'; exit 0 ;;
            *) fail "unknown option $1" "неизвестный параметр $1"; exit 1 ;;
        esac
        shift
    done

    if [ -n "$GAME" ]; then
        [ -d "$(data "$GAME")" ] || { fail "$GAME does not contain People Playground" "в $GAME нет People Playground"; exit 1; }
        games=$(cd "$GAME" && pwd -P)
    else games=$(find_games); fi
    [ -n "$games" ] || { fail "People Playground was not found. Install it in Steam, or add --game \"/path/to/People Playground\"." "People Playground не найдена. Установите её в Steam или добавьте --game \"/путь/к/People Playground\"."; exit 1; }

    from=
    if [ "$ACTION" = install ]; then
        if [ -n "$HERE" ] && [ -f "$HERE/$DLL" ]; then from=$(dirname "$HERE") # lies in the unpacked package
        else
            from=$(mktemp -d) || exit 1
            trap 'rm -rf "$from"' EXIT
            get_package "$from" || exit 1
        fi
    fi

    result=0
    while IFS= read -r game; do
        case "$ACTION" in
            install)
                if [ "$from" = "$game" ]; then # started from the game's own folder: repair
                    check_game "$game" && remove_old_loader "$game" && put_in_place "$game" && say "Repaired: $game" "Исправлено: $game" || result=1
                else install_into "$game" "$from" || result=1; fi ;;
            status)
                if is_complete "$game"; then say "OK: $(versions "$game/EasyModLoader" | head -n1) in $game" "OK: $(versions "$game/EasyModLoader" | head -n1) в $game"
                else say "Not (fully) installed in $game" "Не установлен или установлен не полностью: $game"; result=1; fi ;;
            uninstall)
                is_running "$game" && { fail "close the game first" "сначала закройте игру"; result=1; continue; }
                remove_entries "$game" "$DLL" EasyModLoader.Boot || { fail "could not change the files in $game" "не удалось изменить файлы в $game"; result=1; continue; }
                rm -f "$(data "$game")/Managed/$DLL" && rm -rf "$game/EasyModLoader"
                say "Removed from $game. Your mods in Mods/ are still there." "Удалён из $game. Ваши моды в Mods/ на месте." ;;
        esac
    done <<GAMES
$games
GAMES
    if [ "$ACTION" = install ] && [ $result = 0 ]; then
        say "" ""
        say "Start the game: the corner of the menu now says \"Easy C# mod loader\". It keeps itself up to date." "Запустите игру: в углу меню появится «Easy C# mod loader». Обновляется он сам."
        say "To have it repaired after updates of the game too, paste this into Steam > Properties > Launch options:" "Чтобы он чинился и после обновлений игры, вставьте это в Steam > Свойства > Параметры запуска:"
        printf '\n  %s\n\n' "$OPTION"
        [ -z "$OLD" ] || say "If the launch options still hold the line of the old loader, replace it with this one and unsubscribe from the old loader in the Workshop." \
            "Если в параметрах запуска осталась строка старого загрузчика, замените её этой и отпишитесь от старого загрузчика в Мастерской."
    fi
    exit $result
}

main "$@"
