#!/bin/sh
if ! dotnet --list-runtimes 2>/dev/null | grep -q '^Microsoft[.]NETCore[.]App 10[.]'; then
    url=https://dotnet.microsoft.com/download/dotnet/10.0
    printf 'Install the .NET 10 Runtime, then run this launcher again:\n%s\n' "$url" >&2
    case "$(uname -s)" in
        Darwin) open "$url" ;;
        Linux) command -v xdg-open >/dev/null 2>&1 && xdg-open "$url" ;;
    esac
    exit 1
fi
app_dir=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd) || exit 1
exec dotnet "$app_dir/MessageWipe.dll"
