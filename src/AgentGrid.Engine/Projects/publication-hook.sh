#!/bin/sh
set -eu
event=${0##*/}
refuse () {
    echo "AgentGrid: $1" >&2
    exit 1
}
# Ask Git for the repository's own hook, outside the process-only overlay.
original=$(GIT_CONFIG_COUNT="$AGENTGRID_CONFIG_BASE" git rev-parse --git-path "hooks/$event") || exit 1
run_original () {
    if test -x "$original" && test "$original" != "$0"; then
        "$original" "$@" || exit $?
    fi
}
check_message () {
    while IFS= read -r line || test -n "$line"; do
        if test "$line" != "Signed-off-by: $AGENTGRID_GIT_IDENT"; then
            printf '%s\n' "$line"
        fi
    done | if LC_ALL=C grep -Ei 'claude\.ai/code/session|chatgpt\.com/codex/tasks/|(^|[[:space:]])(co[ -]*authored[ -]*by|co[ -]*author|author|authored[ -]*by|committer|committed[ -]*by|signed[ -]*off[ -]*by|reviewed[ -]*by|assisted[ -]*by|generated[ -]*by|original[ -]*author|acked[ -]*by|tested[ -]*by|suggested[ -]*by|helped[ -]*by)[[:space:]]*(:|=|：)|(generated|created|assisted|powered|written|authored|developed|produced|implemented)[[:space:]]+(by|using|with)[[:space:]]+(the )?[^[:alnum:]]*(claude|anthropic|copilot|github copilot|codex|openai|chatgpt|gpt|gemini|google gemini|cursor|windsurf|aider|deepseek|agentgrid)' >/dev/null; then
        refuse 'Remove co-authors and provider credits before committing or pushing.'
    else
        test "$?" = 1 || refuse 'Cannot inspect commit message.'
    fi
}
require_account () {
    test -n "${AGENTGRID_GIT_IDENT:-}" || refuse 'Cannot verify a human Git account. Sign in on the task host and start a new turn.'
}
check_commit () {
    author=$(git --no-replace-objects show -s --format='%an <%ae>' "$1") || exit 1
    committer=$(git --no-replace-objects show -s --format='%cn <%ce>' "$1") || exit 1
    test "$author" = "$AGENTGRID_GIT_IDENT" && test "$committer" = "$AGENTGRID_GIT_IDENT" || refuse 'Outgoing author or committer differs from the signed-in account.'
    message=$(git --no-replace-objects show -s --format=%B "$1") || exit 1
    printf '%s\n' "$message" | check_message
}
check_push () {
    require_account
    while read -r localref new remoteref old; do
        case "$new" in *[!0]*) ;; *) continue ;; esac
        case "$old" in
            *[!0]*) range=$(git --no-replace-objects rev-list "$old..$new" --) || exit 1 ;;
            *)
                # Ignore only history actually present on the destination.
                refs=$(git ls-remote --heads -- "$1") || exit 1
                set -- "$1" "$new"
                for oid in $(printf '%s\n' "$refs" | cut -f1); do
                    case "$oid" in *[!0-9a-f]*|'') exit 1 ;; esac
                    if git --no-replace-objects cat-file -e "$oid^{commit}" 2>/dev/null; then
                        set -- "$@" "^$oid"
                    fi
                done
                destination=$1
                shift
                range=$(git --no-replace-objects rev-list "$@" --) || exit 1
                set -- "$destination"
                ;;
        esac
        for oid in $range; do check_commit "$oid"; done
    done
}
case "$event" in
    prepare-commit-msg|commit-msg|applypatch-msg)
        require_account
        run_original "$@"
        author=$(git var GIT_AUTHOR_IDENT) || exit 1
        committer=$(git var GIT_COMMITTER_IDENT) || exit 1
        case "$author" in "$AGENTGRID_GIT_IDENT "*) ;; *) refuse 'Commit author differs from the signed-in account.' ;; esac
        case "$committer" in "$AGENTGRID_GIT_IDENT "*) ;; *) refuse 'Committer differs from the signed-in account.' ;; esac
        check_message < "$1"
        ;;
    pre-push)
        input=$(cat) || exit 1
        test -n "$input" || exit 0
        printf '%s\n' "$input" | check_push "$2"
        printf '%s\n' "$input" | run_original "$@"
        ;;
    *) run_original "$@" ;;
esac
