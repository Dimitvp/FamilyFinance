#!/usr/bin/env bash
# Publishes the packages made by "vpk pack" as a GitHub release, for the real app and for the test edition.
# Usage: publish-release.sh <tag> <"vpk upload github" options, without --repoUrl, --token, --tag and --publish>
# Needs GH_TOKEN and GITHUB_REPOSITORY.
#
# The files go up as a draft first and only a complete draft is published. GitHub sometimes drops a request, so both
# steps are tried again. Running the whole job again is safe: a draft left from before is replaced, a published
# release is never touched.
set -euo pipefail

tag=$1
shift

max_attempts=5
first_delay=${RETRY_DELAY:-15} # seconds, doubled after every failed attempt

retry() {
  local attempt delay=$first_delay
  for ((attempt = 1; attempt <= max_attempts; attempt++)); do
    if "$@"; then return 0; fi
    if ((attempt < max_attempts)); then
      echo "::warning::$1: attempt $attempt of $max_attempts failed, trying again in $delay s"
      sleep "$delay"
      delay=$((delay * 2))
    fi
  done
  echo "::error::$1: failed $max_attempts times"
  return 1
}

# The ids of the releases with this tag that are drafts (true) or published (false). "releases/tags/<tag>" has no drafts.
release_ids() {
  gh api "repos/$GITHUB_REPOSITORY/releases?per_page=100" \
    --jq ".[] | select(.tag_name == \"$tag\" and .draft == $1) | .id"
}

# "set -e" does not work inside a function called from "if", so every step returns its failure itself.
upload_draft() {
  local published drafts id
  published=$(release_ids false) || return 1
  if [ -n "$published" ]; then return 0; fi

  drafts=$(release_ids true) || return 1
  for id in $drafts; do
    echo "Removing the unfinished draft $id of $tag"
    gh api -X DELETE "repos/$GITHUB_REPOSITORY/releases/$id" || return 1
  done

  vpk upload github --repoUrl "https://github.com/$GITHUB_REPOSITORY" --token "$GH_TOKEN" --tag "$tag" "${options[@]}"
}

# GitHub may publish the release and still lose the answer, so an already published one is a success.
publish_draft() {
  local published draft
  published=$(release_ids false) || return 1
  if [ -n "$published" ]; then
    echo "$tag is published"
    return 0
  fi

  draft=$(release_ids true) || return 1
  if [ -z "$draft" ]; then
    echo "No draft of $tag yet"
    return 1
  fi
  gh api -X PATCH "repos/$GITHUB_REPOSITORY/releases/$draft" -F draft=false --jq '"Published: " + .html_url'
}

options=("$@")
retry upload_draft
retry publish_draft
