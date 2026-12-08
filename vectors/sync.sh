#!/usr/bin/env bash
# Copies the test vectors from the Tests repository (M6.11, Appendix I.5): the manifest library with the validation
# report the semantic service is expected to return for each manifest (fixtures/manifests/library, with its README,
# which says where each manifest comes from and under which licence), and the old server's recorded answers to one
# manifest and one query (fixtures/compatibility/old-server, T-BC-3). The copy is committed here, so that the kit and
# the API page it generates (vectors/make-api-page.py) need no other checkout; the pull request workflow runs this
# script and fails when the copy is behind: run it, review, commit.
#   vectors/sync.sh                                   clone DWIS-Blackboard-Tests main (depth 1) and copy
#   TESTS_SOURCE=/path/to/DWIS-Blackboard-Tests vectors/sync.sh    copy from a checkout
set -euo pipefail
cd "$(dirname "$0")"

source="${TESTS_SOURCE:-}"
if [ -z "$source" ]; then
  source="$(mktemp -d)/DWIS-Blackboard-Tests"
  git clone -q --depth 1 https://github.com/D-WIS/DWIS-Blackboard-Tests "$source"
fi
[ -d "$source/fixtures/manifests/library" ] || { echo "no fixtures/manifests/library under $source"; exit 1; }

rm -rf manifests old-server
mkdir -p manifests old-server
cp "$source/fixtures/manifests/library/README.md" manifests/README.md
for folder in "$source"/fixtures/manifests/library/*/; do
  name="$(basename "$folder")"
  mkdir -p "manifests/$name"
  cp "$folder/manifest.json" "manifests/$name/manifest.json"
  [ -f "$folder/expected-report.json" ] && cp "$folder/expected-report.json" "manifests/$name/expected-report.json"
done
cp "$source"/fixtures/compatibility/old-server/* old-server/
echo "vectors copied: $(ls -d manifests/*/ | wc -l) manifests with their expected reports, the old server's answers"
