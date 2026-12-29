#!/bin/sh
set -eu

cd "$(dirname "$0")"

TAG="${1:-$(git rev-parse --short HEAD)}"
SOURCE_REVISION_ID="$(git rev-parse HEAD)"

for arch in amd64 arm64; do
  docker buildx build \
    --platform "linux/${arch}" \
    --tag "reciplex-server:${TAG}-${arch}" \
    --build-arg "SOURCE_REVISION_ID=${SOURCE_REVISION_ID}" \
    --load \
    .
done
