set shell := ["pwsh", "-NoProfile", "-Command"]

# List the recipes
default:
    @just --list

# Bump the version from the conventional commits since the last release (or force: patch|minor|major), package, tag, push main and publish a GitHub release with the zip
release bump="auto":
    ./tools/release.ps1 -Bump {{bump}}

# Show what `just release` would do (version and notes), change nothing
release-dry bump="auto":
    ./tools/release.ps1 -Bump {{bump}} -DryRun

# Build dist/ChampionsOfTheSons-<version>.zip without releasing
package:
    ./tools/package-release.ps1
