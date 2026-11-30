#!/usr/bin/env bash
# Release gate. A legacy tag packs lines 17 and 18: release/<PackageMinor>.<PackagePatch>[-suffix], for example
# release/0.0 gives 17.0.0 and 18.0.0, and release/1.2 gives 17.1.2 and 18.1.2.
# A 19 tag, release/19.<minor>.<patch>[-suffix], packs line 19 only, so it is only checked for shape.
# Fails if Directory.Build.props disagrees with a legacy tag. Run from the repository root.
# Usage: build/check-release-version.sh release/0.0   or   release/19.0.0
set -euo pipefail
cd "$(dirname "$0")/.."

tag="${1:?usage: check-release-version.sh <release/minor.patch[-suffix] | release/19.minor.patch[-suffix]>}"
want="${tag#release/}"
status=0

prop() { sed -n "s:.*<$1>\(.*\)</$1>.*:\1:p" Directory.Build.props | head -1; }
if [[ "$tag" == release/19.* ]]; then
  if ! [[ "$want" =~ ^19\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(-[0-9A-Za-z][0-9A-Za-z.-]*)?$ ]]; then
    echo "check-release-version: '$want' is not 19.<minor>.<patch>[-suffix]" >&2
    status=1
  fi
else
  minor="$(prop PackageMinor)"; patch="$(prop PackagePatch)"; suffix="$(prop PackageVersionSuffix)"
  have="$minor.$patch${suffix:+-$suffix}"
  if [ "$have" != "$want" ]; then
    echo "check-release-version: Directory.Build.props has '$have', tag wants '$want'" >&2
    status=1
  fi
fi
exit $status
