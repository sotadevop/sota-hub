#!/bin/sh
# Signs the release that GitHub prepared, and publishes it. Run it yourself, in the Terminal app, because it asks for the
# signing key. Needs gh, signed in to GitHub, and an up-to-date main branch.
#
# Usage: signing/release.sh <version>
set -eu
[ $# -eq 1 ] || { echo "Usage: signing/release.sh 1.2.3"; exit 1; }
version=$1
cd "$(dirname "$0")/.."
repo=sotadevop/sota-hub
stop() { echo "$1 Nothing was published." >&2; exit 1; }

[ "$(gh release view "v$version" -R "$repo" --json isDraft --jq .isDraft)" = true ] || stop "SotaHub $version is already published."

# What is signed has to be the code you have here, so nobody can slip in something else.
commit=$(gh release view "v$version" -R "$repo" --json targetCommitish --jq .targetCommitish)
[ "$commit" = "$(git rev-parse HEAD)" ] || stop "GitHub built $commit, but you have $(git rev-parse HEAD). Update your main branch."

work=$(mktemp -d)
trap 'stty echo 2> /dev/null || true; rm -rf "$work"' EXIT
gh release download "v$version" -R "$repo" -D "$work" -p SotaHub.exe -p SotaHub.Setup.exe -p SotaHub.dmg

echo "SotaHub $version has these changes:"
previous=$(gh release view -R "$repo" --json tagName --jq .tagName 2>/dev/null || true)
if [ -n "$previous" ] && git rev-parse -q --verify "$previous^{commit}" > /dev/null; then
    git --no-pager log --oneline "$previous..HEAD"
else
    git --no-pager log --oneline -20
fi
printf 'Did you expect all of them? Type %s to sign and publish: ' "$version"
read -r answer
[ "$answer" = "$version" ] || stop "Stopped."

list=$work/SHA256SUMS.txt
echo "# SotaHub $version" > "$list"
for file in SotaHub.exe SotaHub.Setup.exe SotaHub.dmg; do
    [ -f "$work/$file" ] || stop "$file is missing in the release."
    echo "$(openssl dgst -sha256 -r "$work/$file" | cut -d ' ' -f 1)  $file" >> "$list"
done

# The key goes straight to openssl. It is never saved and never part of a command, where other programs could see it.
printf 'Copy "SotaHub update key" from the Passwords app and paste it here (nothing appears): '
stty -echo
read -r key
stty echo
echo
printf -- '-----BEGIN EC PRIVATE KEY-----\n%s\n-----END EC PRIVATE KEY-----\n' "$(printf %s "$key" | fold -w 64)" |
    openssl dgst -sha256 -sign /dev/stdin -out "$list.sig" "$list" 2> /dev/null || stop "That isn't the key."

# Both apps must accept the signature, otherwise nobody could update.
for app in src/SotaHub.Core/ReleaseSignature.cs mac/SotaHub/Core/ReleaseSignature.swift; do
    public=$(grep -o '"MFkw[A-Za-z0-9+/=]*"' "$app" | tr -d '"')
    printf -- '-----BEGIN PUBLIC KEY-----\n%s\n-----END PUBLIC KEY-----\n' "$(printf %s "$public" | fold -w 64)" > "$work/public.pem"
    openssl dgst -sha256 -verify "$work/public.pem" -signature "$list.sig" "$list" > /dev/null 2>&1 || stop "$app has another key."
done

gh release upload "v$version" -R "$repo" --clobber "$list" "$list.sig"
gh release edit "v$version" -R "$repo" --draft=false --latest
echo "SotaHub $version is published."
