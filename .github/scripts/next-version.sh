#!/usr/bin/env bash
# Ermittelt die naechste Versionsnummer aus dem letzten Tag (vX.Y.Z) und den
# Commit-Nachrichten seit diesem Tag:
#   "#major" oder "BREAKING CHANGE"            -> X+1.0.0
#   "#minor" oder Betreff "feat: ..."          -> X.Y+1.0
#   alles andere                               -> X.Y.Z+1
# Ohne Tag gilt die Version aus Directory.Build.props. Ist dort eine hoehere
# Version eingetragen als berechnet, wird diese verwendet (manueller Sprung).
#
# Ausgabe (stdout): version=X.Y.Z, tag=vX.Y.Z, previous=<letztes Tag oder leer>
set -euo pipefail

props="${1:-Directory.Build.props}"
base=$(sed -n 's:.*<Version>\([0-9][0-9.]*\)</Version>.*:\1:p' "$props" | head -n1)
if [[ ! "$base" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]]; then
  echo "Keine gueltige <Version> in $props gefunden ('$base')." >&2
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

  # Manuell hoeher gesetzte Basisversion gewinnt.
  highest=$(printf '%s\n%s\n' "$version" "$base" | sort -V | tail -n1)
  version="$highest"
fi

echo "version=$version"
echo "tag=v$version"
echo "previous=$latest"
