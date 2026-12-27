#!/bin/sh
set -eu

cd "$(dirname "$0")"

TAG="${1:-$(git rev-parse --short HEAD)}"

for arch in amd64 arm64; do
  docker buildx build \
    --platform "linux/${arch}" \
    --tag "reciplex-server:${TAG}-${arch}" \
    --load \
    .
done
