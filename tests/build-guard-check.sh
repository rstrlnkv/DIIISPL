#!/usr/bin/env bash
# Build-number guard check (Core standards/versioning.md rules 1-3, 7).
# Run from Git Bash:  bash tests/build-guard-check.sh
# No network. Temp dirs live under mktemp -d and are removed on exit.
#
# scripts/build.cmd is run as  cmd //c ".\\scripts\\build.cmd"  (bare "build.cmd" fails here:
# NoDefaultCurrentDirectoryInExePath=1). Output is matched on ASCII only; the
# refusal message for a shallow clone must contain the word "shallow".
#
# Copies of the tree (clones, exports) get the CURRENT scripts/build.cmd from the code
# root laid over them, so uncommitted changes to build.cmd are what is tested.
# Never runs tests/run-tests.cmd. The exe from the normal build is kept.

unset GIT_DIR GIT_WORK_TREE GIT_INDEX_FILE GIT_COMMON_DIR   # a hook or IDE task must not point the test at the real repository
unset DIIISPL_SIGN_THUMBPRINT DIIISPL_BUILD_PLAN DIIISPL_VERSION DIIISPL_CHANNEL

ROOT=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
[ ! -e "$ROOT/installer/sign.thumbprint" ] || { echo "Use a checkout without signing configured"; exit 1; }
[ -n "$DIIISPL_ROSLYN_PACKAGE" ] || { echo "Set DIIISPL_ROSLYN_PACKAGE for offline checks"; exit 1; }
FAILS=0
fail() { echo "FAIL: $*"; FAILS=$((FAILS + 1)); }

T=$(mktemp -d)
cleanup() { chmod -R u+w "$T" 2>/dev/null; rm -rf "$T"; }
trap cleanup EXIT

SHA=$(git -C "$ROOT" rev-parse HEAD) || { echo "FAIL: no git HEAD in $ROOT"; exit 1; }
COMMON=$(cd "$ROOT" && git rev-parse --git-common-dir)
COMMON=$(cd "$ROOT" && cd "$COMMON" && pwd)    # repository the worktree belongs to

# run_build <dir> [env assignments...] -> sets RC and OUT
run_build() {
  local dir=$1; shift
  OUT=$(cd "$dir" && env "$@" cmd //c ".\\scripts\\build.cmd" 2>&1 </dev/null)
  RC=$?
}

# full_clone <name> -> full (non-shallow) clone at the worktree's HEAD, current scripts/build.cmd laid over
full_clone() {
  local d="$T/$1"
  git clone -q --no-checkout "file://$COMMON" "$d" >/dev/null 2>&1 &&
    git -C "$d" checkout -q "$SHA" >/dev/null 2>&1 || { fail "setup: full clone $1"; return 1; }
  mkdir -p "$d/scripts" && cp "$ROOT/scripts/build.cmd" "$d/scripts/build.cmd"
}

compiled() { [ -e "$1/DIIISPL.exe" ] || [ -e "$1/src/BuildInfo.g.cs" ]; }

# ---- 1. normal build in the code root -------------------------------------
run_build "$ROOT"
EXPECT=$(git -C "$ROOT" rev-list --count HEAD)
GOT=$(grep -a -o 'Number = "[^"]*"' "$ROOT/src/BuildInfo.g.cs" 2>/dev/null | sed 's/.*"\(.*\)"/\1/')
[ "$RC" -eq 0 ] || fail "1: normal build rc=$RC, expected 0"
[ -n "$GOT" ] && [ "$GOT" = "$EXPECT" ] || fail "1: BuildInfo number '$GOT' != git rev-list --count HEAD '$EXPECT'"
grep -aq 'Identifier = ""' "$ROOT/src/BuildInfo.g.cs" || fail "1: local Git count assigned a distribution ID"
grep -aq 'Channel = "stable"' "$ROOT/src/BuildInfo.g.cs" || fail "1: local default must be Stable"

# ---- 2. shallow clone ------------------------------------------------------
S="$T/sclone"
mkdir "$S" && git -C "$S" init -q &&
  git -C "$S" fetch -q --depth 1 "file://$COMMON" "$SHA" >/dev/null 2>&1 &&
  git -C "$S" checkout -q FETCH_HEAD >/dev/null 2>&1 || fail "setup: shallow clone"
if [ "$(git -C "$S" rev-parse --is-shallow-repository 2>/dev/null)" != "true" ]; then
  fail "setup: clone is not shallow"
else
  mkdir -p "$S/scripts" && cp "$ROOT/scripts/build.cmd" "$S/scripts/build.cmd"
  run_build "$S"
  [ "$RC" -ne 0 ] || fail "2: shallow clone built with rc=0"
  echo "$OUT" | grep -aiq 'shallow' || fail "2: output does not name the shallow clone"
  compiled "$S" && fail "2: shallow clone produced DIIISPL.exe/BuildInfo.g.cs (not refused before compiling)"
fi

# ---- 3. GIT_DIR / GIT_WORK_TREE set ---------------------------------------
if full_clone gitenv; then
  G="$T/gitenv"
  run_build "$G" "GIT_DIR=$T/no-such.git"
  [ "$RC" -ne 0 ] || fail "3: GIT_DIR=no-such.git built with rc=0"
  compiled "$G" && fail "3: GIT_DIR set, yet compiled (not refused before compiling)"
  rm -f "$G/DIIISPL.exe" "$G/src/BuildInfo.g.cs"

  run_build "$G" "GIT_WORK_TREE=$G"
  [ "$RC" -ne 0 ] || fail "3: GIT_WORK_TREE set built with rc=0"
  compiled "$G" && fail "3: GIT_WORK_TREE set, yet compiled (not refused before compiling)"
fi

# ---- 4. no git repository at all ------------------------------------------
N="$T/norepo"
mkdir "$N" && git -C "$ROOT" archive HEAD | tar -x -C "$N" || fail "setup: git archive export"
mkdir -p "$N/scripts" && cp "$ROOT/scripts/build.cmd" "$N/scripts/build.cmd"
run_build "$N"
[ "$RC" -ne 0 ] || fail "4: tree without a repository built with rc=0 (silent fallback)"
compiled "$N" && fail "4: no repository, yet compiled (not refused before compiling)"

# ---- 5. git top level is not the repository root -------------------------
P="$T/parent"
mkdir -p "$P/sub" && git -C "$ROOT" archive HEAD | tar -x -C "$P/sub" || fail "setup: export into subfolder"
mkdir -p "$P/sub/scripts" && cp "$ROOT/scripts/build.cmd" "$P/sub/scripts/build.cmd"
git -C "$P" init -q &&
  git -C "$P" add -A >/dev/null 2>&1 &&
  git -c user.name=t -c user.email=t@t -C "$P" commit -q -m one >/dev/null 2>&1 || fail "setup: parent repo"
run_build "$P/sub"
[ "$RC" -ne 0 ] || fail "5: build.cmd in a subfolder of a foreign repo built with rc=0"
compiled "$P/sub" && fail "5: foreign top level, yet compiled (not refused before compiling)"

# ---- 6. replace refs / grafts ---------------------------------------------
if full_clone replaced; then
  R="$T/replaced"
  if git -C "$R" rev-parse -q --verify HEAD~2 >/dev/null; then
    git -C "$R" replace HEAD~1 HEAD~2 >/dev/null 2>&1 || fail "setup: git replace"
    run_build "$R"
    [ "$RC" -ne 0 ] || fail "6: replace ref present, built with rc=0"
    compiled "$R" && fail "6: replace ref present, yet compiled (not refused before compiling)"
  else
    fail "setup: history too short for a replace ref"
  fi
fi
if full_clone grafted; then
  R="$T/grafted"
  mkdir -p "$R/.git/info"
  echo "$(git -C "$R" rev-parse HEAD)" > "$R/.git/info/grafts"   # HEAD made parentless
  run_build "$R"
  [ "$RC" -ne 0 ] || fail "6: .git/info/grafts present, built with rc=0"
  compiled "$R" && fail "6: grafts present, yet compiled (not refused before compiling)"
fi

# ---- 6b. repository without commits: rev-list --count gives no number -------
E="$T/empty"
mkdir "$E" && git -C "$E" init -q || fail "setup: empty repo"
git -C "$ROOT" archive HEAD | tar -x -C "$E" || fail "setup: export into empty repo"
mkdir -p "$E/scripts" && cp "$ROOT/scripts/build.cmd" "$E/scripts/build.cmd"
run_build "$E"
[ "$RC" -ne 0 ] || fail "6b: repo with no commits built with rc=0 (fallback number)"
compiled "$E" && fail "6b: repo with no commits, yet compiled (not refused before compiling)"

# ---- 7. installer version equals AssemblyInfo.cs --------------------------
# build-msi.cmd cannot run here (needs nuget/WiX, network), so this is a static
# check of the default it sets: a literal default must match AssemblyInfo.cs,
# otherwise the script must read AssemblyInfo.cs itself.
ASM=$(grep -a -o 'AssemblyVersion("[0-9.]*")' "$ROOT/src/AssemblyInfo.cs" | sed 's/.*("\(.*\)")/\1/')
ASM3=$(echo "$ASM" | cut -d. -f1-3)
MSI="$ROOT/installer/build-msi.cmd"
# Exercise the real validation block using a copy truncated before packaging.
M="$T/msi"
mkdir -p "$M/installer"
mkdir -p "$M/src" && cp "$ROOT/src/AssemblyInfo.cs" "$M/src/AssemblyInfo.cs"
awk '{print} /^endlocal & set / {print "echo COMPUTED=%VERSION%"; print "exit /b 0"; exit}' "$MSI" > "$M/installer/build-msi.cmd"
grep -aq '^echo COMPUTED=' "$M/installer/build-msi.cmd" || fail "7: setup: probe line not inserted"
msi_sandbox() {   # env assignments... -> OUT, RC
  OUT=$(cd "$M" && env "$@" cmd //c ".\\installer\\build-msi.cmd" 2>&1 </dev/null)
  RC=$?
}
if [ -z "$ASM3" ]; then
  fail "7: cannot read AssemblyVersion from AssemblyInfo.cs"
else
  msi_sandbox DIIISPL_CHANNEL=stable
  GOTV=$(echo "$OUT" | tr -d '\r' | sed -n 's/^COMPUTED=//p')
  [ "$GOTV" = "$ASM3" ] || fail "7: build-msi.cmd computed version '$GOTV', AssemblyInfo.cs says $ASM3"
  [ "$RC" -eq 0 ] || fail "7: valid default version failed in the truncated probe (rc=$RC)"

  # 7b. ordinary versions pass; noncanonical and out-of-range MSI versions do not.
  msi_sandbox DIIISPL_VERSION=0.2.4 DIIISPL_CHANNEL=stable
  echo "$OUT" | grep -aqi 'refused' && fail "7b: normal DIIISPL_VERSION/CHANNEL refused"
  [ "$(echo "$OUT" | tr -d '\r' | sed -n 's/^COMPUTED=//p')" = "0.2.4" ] || fail "7b: DIIISPL_VERSION=0.2.4 not handed on"
  msi_sandbox DIIISPL_VERSION=255.255.65535 DIIISPL_CHANNEL=stable
  [ "$RC" -eq 0 ] || fail "7b: maximum MSI version rejected (rc=$RC)"
  for bad in 0.2.4-dev.1 01.2.3 1.02.3 1.2.03 256.0.0 0.256.0 0.0.65536; do
    msi_sandbox "DIIISPL_VERSION=$bad" DIIISPL_CHANNEL=stable
    [ "$RC" -ne 0 ] && echo "$OUT" | grep -aq 'Refused: MSI version' ||
      fail "7b: invalid MSI version '$bad' did not produce the expected refusal"
  done
fi

# ---- 8. build-msi.cmd refuses hostile env values before running them ------
# Refusal comes before any download (nuget/WiX); a value that gets through would
# print PWNED. Values: command separator, and a double quote.
for assign in 'DIIISPL_VERSION=1 & echo PWNED' 'DIIISPL_CHANNEL=dev & echo PWNED' 'DIIISPL_VERSION=1"x' 'DIIISPL_CHANNEL=dev"x'; do
  msi_sandbox "$assign"
  [ "$RC" -ne 0 ] || fail "8: build-msi.cmd accepted $assign (rc=0)"
  echo "$OUT" | grep -aq 'PWNED' && fail "8: build-msi.cmd ran the command inside $assign"
  echo "$OUT" | grep -aqi 'refused' || fail "8: build-msi.cmd did not refuse $assign"
done

# Test the EXE preflight in a copy ending before any packaging or signing.
awk '/^rem These four/ {print "exit /b 0"; exit} {print}' "$MSI" > "$M/installer/build-msi.cmd"
if grep -aq '^exit /b 0' "$M/installer/build-msi.cmd" && ! grep -qi 'nuget' "$M/installer/build-msi.cmd"; then
  cp "$ROOT/DIIISPL.exe" "$ROOT/.channel" "$M/" || fail "9: missing local Stable build"
  msi_sandbox
  [ "$RC" -eq 0 ] || fail "9: matching EXE rejected: $OUT"
  msi_sandbox DIIISPL_VERSION=1.2.3
  [ "$RC" -ne 0 ] || fail "9: accepted ProductVersion different from EXE"
  echo dev > "$M/.channel"
  msi_sandbox DIIISPL_CHANNEL=dev
  [ "$RC" -ne 0 ] || fail "9: stale marker relabeled Stable EXE as Dev"
else
  fail "9: preflight copy was not truncated"
fi

for channel in beta unknown; do
  run_build "$ROOT" "DIIISPL_CHANNEL=$channel"
  [ "$RC" -ne 0 ] || fail "10: unsupported $channel silently built a different channel"
done
echo '{"status":"preview"}' > "$T/preview.json"
run_build "$ROOT" "DIIISPL_BUILD_PLAN=$(cygpath -w "$T/preview.json")"
[ "$RC" -ne 0 ] || fail "10: unreserved build returned success"

# ---- 11. reserved build on Git for Windows, including its LF pipe output ----
# A disposable one-commit project makes the expected ID independent of release history.
R="$T/reserved"
mkdir -p "$R/scripts" "$R/src"
git -C "$ROOT" archive "$SHA" src scripts installer/sign.cmd installer/inno/Migration.ps1 licenses LICENSE CHANGELOG.md CHANGELOG.ru.md .gitignore | tar -xf - -C "$R" || exit 1
cp "$ROOT/scripts/build.cmd" "$ROOT/scripts/BuildMetadata.cs" "$ROOT/scripts/roslyn.cmd" "$ROOT/scripts/compile-managed.cmd" "$R/scripts/" || exit 1
cp "$ROOT/src/ReleasePolicy.cs" "$ROOT/src/UpdateSession.cs" "$ROOT/src/Updater.cs" "$R/src/" || exit 1
cat > "$R/src/AssemblyInfo.cs" <<'CS'
using System.Reflection;
[assembly: AssemblyVersion("0.2.1.0")]
[assembly: AssemblyFileVersion("0.2.1.0")]
[assembly: AssemblyInformationalVersion("0.2.1-dev.1")]
CS
git -C "$R" init -q -b dev && git -C "$R" add . &&
  git -C "$R" -c user.name=Fixture -c user.email=test@example.invalid commit -qm fixture || exit 1
REV=$(git -C "$R" rev-parse HEAD) || exit 1
cat > "$T/reserved.json" <<JSON
{"project":"diiispl","family":"0E2BE8B0-FF5F-4590-9D0A-F7D9E6C6BDC1","platformCheck":"msi",
 "source":"$REV","version":"0.2.1","sourceVersion":"0.2.1","channel":"DEV","stage":"DEV",
 "status":"reserved","iteration":1,"request":"bid1-1-test","gitCount":1,"buildNumber":42,"revision":1,"buildIdentifier":"002B42a"}
JSON
PLAN=$(cygpath -w "$T/reserved.json")
for ref in dev detached; do
  if [ "$ref" = detached ]; then git -C "$R" checkout --detach -q "$REV" || exit 1; fi
  run_build "$R" DIIISPL_CHANNEL=dev "DIIISPL_BUILD_PLAN=$PLAN"
  [ "$RC" -eq 0 ] && grep -aq 'Identifier = "002B42a"' "$R/src/BuildInfo.g.cs" ||
    fail "11: valid $ref build refused or lost its ID: $OUT"
done
if grep -aq '^exit /b 0' "$M/installer/build-msi.cmd" && ! grep -qi 'nuget' "$M/installer/build-msi.cmd"; then
  # Validate the actual reserved checkout. A copied EXE and plan cannot prove source identity.
  cp "$M/installer/build-msi.cmd" "$R/installer/build-msi.cmd" || exit 1
  M="$R"
  msi_sandbox DIIISPL_CHANNEL=dev "DIIISPL_BUILD_PLAN=$PLAN"
  [ "$RC" -eq 0 ] || fail "11: installer rejected the reserved EXE: $OUT"
  msi_sandbox DIIISPL_CHANNEL=dev
  [ "$RC" -ne 0 ] || fail "11: installer accepted the reserved EXE without its plan"
  msi_sandbox DIIISPL_CHANNEL=dev "DIIISPL_BUILD_PLAN=$PLAN" "GIT_DIR=$(cygpath -w "$R/.git")"
  [ "$RC" -ne 0 ] || fail "11: installer accepted an inherited Git directory"
  for pair in 'DEV dev' 'diiispl magickeys' 'msi wrong' '0E2BE8B0 0E2BE8B1' 'sourceVersion":"0.2.1 sourceVersion":"0.2.2'; do
    sed "s/${pair% *}/${pair#* }/" "$T/reserved.json" > "$T/foreign.json" || exit 1
    msi_sandbox DIIISPL_CHANNEL=dev "DIIISPL_BUILD_PLAN=$(cygpath -w "$T/foreign.json")"
    [ "$RC" -ne 0 ] || fail "11: installer accepted mismatched metadata ($pair)"
  done
  git -C "$R" -c user.name=Fixture -c user.email=test@example.invalid commit --allow-empty -qm moved || exit 1
  msi_sandbox DIIISPL_CHANNEL=dev "DIIISPL_BUILD_PLAN=$PLAN"
  [ "$RC" -ne 0 ] || fail "11: installer accepted old EXE and plan after HEAD moved"
  git -C "$R" checkout -q --detach "$REV" || exit 1
  echo '// fixture edit' >> "$R/src/AssemblyInfo.cs"
  msi_sandbox DIIISPL_CHANNEL=dev "DIIISPL_BUILD_PLAN=$PLAN"
  [ "$RC" -ne 0 ] || fail "11: installer accepted modified source"
  git -C "$R" restore --worktree -- src/AssemblyInfo.cs || exit 1
fi
git -C "$R" checkout -q -b dev-extra || exit 1
run_build "$R" DIIISPL_CHANNEL=dev "DIIISPL_BUILD_PLAN=$PLAN"
[ "$RC" -ne 0 ] && echo "$OUT" | grep -q 'branch does not match' ||
  fail "11: a branch sharing the channel prefix was accepted"
git -C "$R" checkout -q dev || exit 1
echo '// fixture edit' >> "$R/src/AssemblyInfo.cs"
run_build "$R" DIIISPL_CHANNEL=dev "DIIISPL_BUILD_PLAN=$PLAN"
[ "$RC" -ne 0 ] && echo "$OUT" | grep -q 'local changes' ||
  fail "11: dirty source was accepted"

# ---------------------------------------------------------------------------
if [ "$FAILS" -ne 0 ]; then
  exit 1
fi
echo OK
