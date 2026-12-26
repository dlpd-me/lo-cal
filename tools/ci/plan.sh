#!/usr/bin/env bash
# この実行で build-and-test（Windows のランナー）を動かす必要があるかを決める。ci.yml の precheck ジョブが使う。
#
# 省くのは次の 2 つだけ。どちらとも言い切れないとき（履歴や API を読めないときを含む）は、必ず動かす。
#   1. ビルドにも配布物にも使わない文書だけの変更（PR と main への push）
#   2. PR のマージによる main への push で、できた中身が、その PR の CI で検証済みのものと同じ
# タグの push と手動実行では、いつも動かす。
#
# 入力（環境変数）: EVENT_NAME, REF, REPO, BEFORE（push の前のコミット）, GH_TOKEN（Actions の読み取りだけ）
# 出力: GITHUB_OUTPUT に build=true|false。理由はログと実行の概要に書く。
# テストは tests/Workflow/test-ci-plan.sh。
set -euo pipefail

decide() { # $1 = true|false, $2 = 理由
  echo "build=$1" >> "$GITHUB_OUTPUT"
  local text="build-and-test を実行する"
  [ "$1" = true ] || text="build-and-test を省く"
  echo "$text: $2" | tee -a "${GITHUB_STEP_SUMMARY:-/dev/null}"
  exit 0
}

# 許可リスト。ここに無いものはすべてビルドとテストの対象にする。
# README.md・LICENSE・dist/ はライセンスの確認か配布物に使うので、入れない。
is_document() {
  case "$1" in
    doc/*/*) case "$1" in doc/images/*.png | doc/mock/*.html) return 0 ;; esac; return 1 ;;
    README.md) return 1 ;;
    doc/*.md) return 0 ;;
    */*) return 1 ;;
    *.md) return 0 ;; # リポジトリ直下の文書
  esac
  return 1
}

only_documents() { # $1..$2 の差分が文書だけか。差分が無いときは「文書だけ」とみなさない。
  # 移動は削除と追加に分ける（コードを doc/ へ移した変更を、文書の追加だけに見せないため）。
  local list f
  list="$(mktemp)"
  git diff --name-only --no-renames -z "$1" "$2" > "$list" || return 1
  [ -s "$list" ] || return 1
  while IFS= read -r -d '' f; do
    is_document "$f" || { echo "文書以外の変更: $f"; return 1; }
  done < "$list"
}

verified_by_pr() { # $1 = PR の head。その PR の最新の CI が成功し、build-and-test も実際に動いて成功したか。
  local id ok
  # 成功した実行だけを探すと、後の失敗を見落とす。すべての実行を取り、最後に始まった（再実行を含む）ものだけを見る。
  # 終わっていない実行がある、同じ head の PR が複数ある、一覧が 1 ページに収まらないときは、確認できないものとする。
  # マージした PR では実行の pull_requests が空になり、PR の番号では照合できないので、head のブランチで見分ける。
  id="$(gh api "repos/$REPO/actions/workflows/ci.yml/runs?head_sha=$1&event=pull_request&per_page=100" --jq '
    .total_count as $total | .workflow_runs
    | if length == 0 or length != $total then empty
      elif any(.[]; .status != "completed") then empty
      elif ([.[] | [.head_repository.full_name, .head_branch]] | unique | length) != 1 then empty
      else max_by([.run_started_at, .run_number]) | select(.conclusion == "success") | .id end')" || return 1
  [ -n "$id" ] || return 1
  # 実行全体の成功だけでは、build-and-test を省いた回と区別できない。ジョブの結果を見る。
  ok="$(gh api "repos/$REPO/actions/runs/$id/jobs?per_page=100" \
    --jq '[.jobs[] | select(.name == "build-and-test") | .conclusion] == ["success"]')" || return 1
  [ "$ok" = true ] || return 1
  echo "検証済みの実行: $id"
}

read -r -a commit <<< "$(git rev-list --parents -n 1 HEAD)"
parents=("${commit[@]:1}")

if [ "$EVENT_NAME" = pull_request ]; then
  # checkout したのは、PR を main へマージした結果。1 つ目の親（main）との差が PR 全体の変更になる。
  [ "${#parents[@]}" -eq 2 ] || decide true "PR のマージ結果を読めない"
  if only_documents "${parents[0]}" HEAD; then decide false "文書だけの変更"; fi
  decide true "ビルド・配布物・CI に影響しうる変更がある"
fi

if [ "$EVENT_NAME" = push ] && [ "$REF" = refs/heads/main ]; then
  git merge-base --is-ancestor "$BEFORE" HEAD 2>/dev/null || decide true "push の前のコミットからの差分を読めない"
  if only_documents "$BEFORE" HEAD; then decide false "文書だけの変更"; fi

  # PR の head が main の最新を含んでいれば、PR の CI が試したマージ結果は head と同じ中身になる。
  # マージコミットの中身も head と同じなら、同じものをもう一度検証することになる。
  if [ "${#parents[@]}" -eq 2 ] && [ "${parents[0]}" = "$(git rev-parse "$BEFORE")" ] &&
    git merge-base --is-ancestor "${parents[0]}" "${parents[1]}" &&
    git diff --quiet "${parents[1]}" HEAD; then
    if verified_by_pr "${parents[1]}"; then decide false "PR の CI で検証済みの中身と同じ（${parents[1]}）"; fi
    decide true "PR の最新の CI の成功を確認できない"
  fi
  decide true "PR の CI で検証していない中身"
fi

decide true "タグの push・手動実行"
