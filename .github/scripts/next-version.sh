#!/usr/bin/env bash
# Computes the next version number from the latest tag (vX.Y.Z) and the
# commit messages since that tag:
#   "#major" or "BREAKING CHANGE"              -> X+1.0.0
#   "#minor" or subject "feat: ..."            -> X.Y+1.0
#   anything else                              -> X.Y.Z+1
# Without a tag, the version from Directory.Build.props is used. If a higher
# version is set there than computed, that one wins (manual jump).
#
# Output (stdout): version=X.Y.Z, tag=vX.Y.Z, previous=<latest tag or empty>
set -euo pipefail

props="${1:-Directory.Build.props}"
base=$(sed -n 's:.*<Version>\([0-9][0-9.]*\)</Version>.*:\1:p' "$props" | head -n1)
if [[ ! "$base" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]]; then
  echo "No valid <Version> found in $props ('$base')." >&2
  exit 1
fi

latest=$(git tag --list 'v[0-9]*.[0-9]*.[0-9]*' --sort=-v:refname | head -n1)

if [[ -z "$latest" ]]; then
  version="$base"
else
  IFS=. read -r major minor patch <<<"${latest#v}"
  log=$(git log --format='%s%n%b' "$latest..HEAD")
  if grep -qiE '#major|BREAKING[ -]CHANGE' <<<"$log"; then
    major=$((major + 1)); minor=0; patch=0
  elif grep -qiE '#minor|^feat(\([^)]*\))?!?:' <<<"$log"; then
    minor=$((minor + 1)); patch=0
  else
    patch=$((patch + 1))
  fi
  version="$major.$minor.$patch"

  # A manually raised base version wins.
  highest=$(printf '%s\n%s\n' "$version" "$base" | sort -V | tail -n1)
  version="$highest"
fi

echo "version=$version"
echo "tag=v$version"
echo "previous=$latest"
