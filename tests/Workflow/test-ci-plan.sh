#!/usr/bin/env bash
# tools/ci/plan.sh の判定のテスト。一時フォルダに小さなリポジトリを作り、gh は偽物に差し替える。
# ネットワークは使わない。1 件でも期待と違えば失敗する。
set -euo pipefail
export LC_ALL=C.UTF-8 GIT_CONFIG_GLOBAL=/dev/null GIT_CONFIG_NOSYSTEM=1
export GIT_AUTHOR_NAME=t GIT_AUTHOR_EMAIL=t@example.com GIT_COMMITTER_NAME=t GIT_COMMITTER_EMAIL=t@example.com

plan="$(cd "$(dirname "$0")/../.." && pwd)/tools/ci/plan.sh"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
failed=0

# 偽の gh。応答の JSON に、plan.sh が渡した --jq の式をそのまま（jq で）適用する。
# GH_RUNS は「結果:build-and-test の結果」を古い順に空白で並べたもの。結果が in_progress なら実行中。
#   @ で始まる回は、ほかより後に再実行したもの。+ で始まる回は、別のブランチの PR のもの。
# error は API の失敗、more は 1 ページに収まらない一覧。
mkdir "$work/bin"
cat > "$work/bin/gh" <<'GH'
#!/usr/bin/env bash
set -euo pipefail
[ "$1" = api ] && [ "$3" = --jq ] && [ "$GH_RUNS" != error ] || exit 1
runs='[]'; jobs='{}'; n=0; extra=0
for r in $GH_RUNS; do
  if [ "$r" = more ]; then extra=1; continue; fi
  n=$((n + 1)); started=$n; branch=topic
  case "$r" in @*) started=$((n + 50)); r="${r#@}" ;; +*) branch=other; r="${r#+}" ;; esac
  runs="$(jq -c --argjson n $n --argjson s $started --arg b $branch --arg c "${r%%:*}" '. + [{
    id: (100 + $n), run_number: $n, run_started_at: "2026-01-01T00:00:\($s + 10)Z", head_branch: $b, head_repository: {full_name: "o/r"},
    status: (if $c == "in_progress" then $c else "completed" end), conclusion: (if $c == "in_progress" then null else $c end)}]' <<< "$runs")"
  jobs="$(jq -c --arg id $((100 + n)) --arg c "${r#*:}" '.[$id] = {jobs: [{name: "precheck", conclusion: "success"}, {name: "build-and-test", conclusion: $c}]}' <<< "$jobs")"
done
case "$2" in
  # GitHub と同じく、新しい順に返す
  "repos/o/r/actions/workflows/ci.yml/runs?head_sha=$GH_HEAD&event=pull_request&per_page=100")
    jq -r "$4" <<< "$(jq -c --argjson x $extra '{total_count: (length + $x), workflow_runs: reverse}' <<< "$runs")" ;;
  repos/o/r/actions/runs/*/jobs\?per_page=100)
    id="${2#repos/o/r/actions/runs/}"; jq -r "$4" <<< "$(jq -c --arg id "${id%%/*}" '.[$id]' <<< "$jobs")" ;;
  *) echo "想定外の呼び出し: $*" >&2; exit 1 ;;
esac
GH
chmod +x "$work/bin/gh"

repo="$work/repo"
git init -q -b main "$repo"
cd "$repo"
put() { mkdir -p "$(dirname "$1")"; echo "$RANDOM$RANDOM" > "$1"; git add -A; git commit -q -m "$1"; }
put src/a.cs
put doc/a.md
root="$(git rev-parse HEAD)"

check() { # $1 = 名前, $2 = 期待する build, $3 = イベント, $4 = ref, $5 = push の前のコミット, $6 = GH_RUNS
  local out="$work/out" log
  : > "$out"
  log="$(PATH="$work/bin:$PATH" EVENT_NAME="$3" REF="$4" REPO=o/r BEFORE="$5" GH_RUNS="${6-error}" \
    GH_HEAD="$(git rev-parse -q --verify HEAD^2 || true)" GITHUB_OUTPUT="$out" GITHUB_STEP_SUMMARY=/dev/null bash "$plan" 2>&1)" || log="$log（終了コード $?）"
  if [ "$(cat "$out")" = "build=$2" ]; then echo "OK   $1"; else failed=1; echo "NG   $1"; echo "$log"; fi
}

# main から枝を作って変更し、main へマージする。$1 = 変更するファイル（複数可）
merge() {
  git checkout -q -B main "$root"; git checkout -q -B topic
  for f in "$@"; do put "$f"; done
  git checkout -q main; git merge -q --no-ff -m merge topic
}

for f in doc/a.md doc/b.md NOTES.md doc/mock/index.html doc/images/new.png 'doc/日本語 の文書.md'; do
  merge "$f"; check "PR: 文書だけ: $f" false pull_request refs/pull/1/merge ''
done
for f in README.md LICENSE dist/README.txt dist/THIRD-PARTY-NOTICES.txt Directory.Packages.props global.json src/Calendar.App/packages.lock.json \
  .github/workflows/ci.yml .github/a.yml tools/ci/plan.sh tools/a.txt installer/Calendar.iss src/a.cs src/doc/x.md doc/samples/work.ics doc/tool.ps1 doc/images/x.ps1 src/new.md tools/new.md; do
  merge "$f"; check "PR: 文書ではない: $f" true pull_request refs/pull/1/merge ''
done
merge doc/a.md src/a.cs; check 'PR: 文書とコード' true pull_request refs/pull/1/merge ''
git checkout -q -B main "$root"; git checkout -q -B topic; git mv src/a.cs doc/moved.md; git commit -q -m mv
git checkout -q main; git merge -q --no-ff -m merge topic
check 'PR: コードを doc/ へ移した' true pull_request refs/pull/1/merge ''
git checkout -q topic; check 'PR: マージ結果ではない' true pull_request refs/pull/1/merge ''

merge src/a.cs
ok=success:success
check 'main: 検証済みの PR のマージ' false push refs/heads/main "$root" "$ok"
check 'main: 失敗の後の最新が成功' false push refs/heads/main "$root" "failure:failure cancelled:cancelled $ok"
check 'main: PR の CI が build-and-test を省いていた' true push refs/heads/main "$root" success:skipped
check 'main: PR の CI が無い' true push refs/heads/main "$root" ''
check 'main: 古い成功の後の最新が失敗' true push refs/heads/main "$root" "$ok failure:failure"
check 'main: 古い成功の後の最新が、ほかのジョブで失敗' true push refs/heads/main "$root" "$ok failure:success"
check 'main: 古い成功の後の最新がキャンセル' true push refs/heads/main "$root" "$ok cancelled:cancelled"
check 'main: 古い成功の後の最新が実行中' true push refs/heads/main "$root" "$ok in_progress:"
check 'main: 古い成功の後の最新がスキップ' true push refs/heads/main "$root" "$ok success:skipped"
check 'main: 古い回を後から再実行して失敗' true push refs/heads/main "$root" "@failure:failure $ok"
check 'main: 古い回を再実行中' true push refs/heads/main "$root" "in_progress: $ok"
check 'main: 同じ head の別の PR がある' true push refs/heads/main "$root" "+$ok $ok"
check 'main: 一覧が 1 ページに収まらない' true push refs/heads/main "$root" "$ok more"
check 'main: API の失敗' true push refs/heads/main "$root" error
check 'main: 前のコミットが不明' true push refs/heads/main 0000000000000000000000000000000000000000 "$ok"
check 'main: 前のコミットが空' true push refs/heads/main '' "$ok"
check 'main: マージの前にも push されたコミットがある' true push refs/heads/main "$root^" "$ok"
check 'タグ' true push refs/tags/v1.2.3 0000000000000000000000000000000000000000 "$ok"
check '手動実行' true workflow_dispatch refs/heads/main '' "$ok"
merge doc/a.md
check 'main: 文書だけ' false push refs/heads/main "$root" ''
check '文書だけのコミットへのタグ' true push refs/tags/v1.2.3 "$root" "$ok"
check '文書だけのブランチでの手動実行' true workflow_dispatch refs/heads/topic '' "$ok"

git checkout -q -B main "$root"; put src/a.cs
check 'main: 直接の push' true push refs/heads/main "$root" "$ok"
git checkout -q -B topic "$root"; put src/b.cs
git checkout -q main; before="$(git rev-parse HEAD)"; git merge -q --no-ff -m merge topic
check 'main: PR が main の最新を含まない' true push refs/heads/main "$before" "$ok"
merge src/a.cs; echo changed > src/a.cs; git commit -qa --amend --no-edit
check 'main: マージのときに中身を変えた' true push refs/heads/main "$root" "$ok"

[ "$failed" -eq 0 ] || { echo '期待と違う判定がある' >&2; exit 1; }
