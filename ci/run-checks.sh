#!/bin/sh
set -eu

ROOT_DIR=$(CDPATH= cd -- "$(dirname -- "$0")/.." && pwd)
REPORTS_DIR="${REPORTS_DIR:-/reports}"
export VSTEST_DISABLE_ARTIFACTS_DIRECTORY_VERIFICATION="${VSTEST_DISABLE_ARTIFACTS_DIRECTORY_VERIFICATION:-1}"
DOTNET_REPORTS_DIR="$REPORTS_DIR/dotnet"
SPA_DIR="$ROOT_DIR/src/Reciplex.Client.Spa"

mkdir -p "$DOTNET_REPORTS_DIR"
cd "$ROOT_DIR"

status=0

echo "==> Restoring .NET solution"
if ! dotnet restore reciplex.sln; then
  status=1
fi

echo "==> Running C# unit tests"
for project in src/Tests.*/*.csproj; do
  name=$(basename "$project" .csproj)
  echo "--> $name"
  if ! dotnet test "$project" \
    --configuration Release \
    --no-restore \
    --results-directory "$DOTNET_REPORTS_DIR" \
    --logger "trx;LogFileName=${name}.trx" \
    --logger "html;LogFileName=${name}.html" \
    --collect:"XPlat Code Coverage"; then
    status=1
  fi
done

echo "==> Generating C# code coverage report"
if ! dotnet tool restore; then
  status=1
fi
if ! dotnet reportgenerator \
  "-reports:$DOTNET_REPORTS_DIR/**/coverage.cobertura.xml" \
  "-targetdir:$DOTNET_REPORTS_DIR/coverage" \
  "-reporttypes:Html;TextSummary" \
  "-sourcedirs:$ROOT_DIR"; then
  status=1
fi

echo "==> Running ESLint"
ESLINT_REPORT="$REPORTS_DIR/eslint.txt"
ESLINT_HTML_REPORT="$REPORTS_DIR/eslint.html"
if ! (cd "$SPA_DIR" && yarn eslint . --format stylish) >"$ESLINT_REPORT" 2>&1; then
  status=1
fi
if ! (cd "$SPA_DIR" && yarn eslint . --format html --output-file "$ESLINT_HTML_REPORT"); then
  status=1
fi
cat "$ESLINT_REPORT"

echo "==> Running Prettier"
PRETTIER_REPORT="$REPORTS_DIR/prettier.txt"
if ! (cd "$SPA_DIR" && yarn prettier --check .) >"$PRETTIER_REPORT" 2>&1; then
  status=1
fi
cat "$PRETTIER_REPORT"

if [ "$status" -ne 0 ]; then
  echo "One or more checks failed. Reports are in $REPORTS_DIR."
  exit 1
fi

echo "All checks passed. Reports are in $REPORTS_DIR."
