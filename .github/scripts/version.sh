#!/usr/bin/env bash
# One version number for a commit, the same in every workflow (Windows, APK, Google Play): the number of commits on
# the way to it, plus 300 so it stays above the versions already installed (Windows 1.0.205, APK 1.0.212 on 10.12.2026).
# Needs the whole history: actions/checkout with fetch-depth: 0.
set -eu
echo "1.0.$(( $(git rev-list --count HEAD) + 300 ))"
