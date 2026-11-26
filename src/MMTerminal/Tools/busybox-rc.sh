# MMTerminal: startup file for the "Linux local (BusyBox)" shell.
# Loaded through $ENV. Kept in a file because busybox-w32 rewrites every '\' to '/'
# in inherited environment variables, which mangles a PS1 passed through the environment.

ESC=$(printf '\033')
PS1="\[${ESC}[1;38;5;79m\]\u@\h\[${ESC}[0m\] \[${ESC}[1;34m\]\w\[${ESC}[0m\] \$ "

alias ls='ls --color=auto'
alias ll='ls -alhF --color=auto'
alias la='ls -A --color=auto'
alias l='ls -CF --color=auto'
alias grep='grep --color=auto'
alias ..='cd ..'
alias ...='cd ../..'
alias cls='clear'

# Drive access the way Git Bash / WSL spell it: /d, /d/pasta, /mnt/d/pasta -> d:/pasta
cd() {
    case "$1" in
        /mnt/[a-zA-Z] | /mnt/[a-zA-Z]/*) cd "${1#/mnt}" ;;
        /[a-zA-Z]) command cd "${1#/}:/" ;;
        /[a-zA-Z]/*) _mm_p=${1#/}; command cd "${_mm_p%%/*}:/${_mm_p#?/}" ;;
        *) command cd "$@" ;;
    esac
}

drives() {
    for _mm_l in C D E F G H I J K L M N O P Q R S T U V W X Y Z; do
        [ -d "$_mm_l:/" ] && printf '%s: ' "$_mm_l"
    done
    echo
}

printf '%s[90mBusyBox · unidades: %s%s[90m· ex.: cd /d  ou  cd d:/  · ll, la, drives%s[0m\n' \
    "$ESC" "$(drives | tr -d '\n')" "$ESC" "$ESC"
