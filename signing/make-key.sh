#!/bin/sh
# Makes the key that signs SotaHub's releases, and helps to save it in Apple's Passwords app. Run it once, yourself, in the
# Terminal app on a Mac. Don't let an AI or anybody else see the key.
#
# If the key is ever lost, make a new one and put its public half into SotaHub. Everybody then has to download that version by hand.
set -eu
trap 'stty echo 2> /dev/null || true; printf "" | pbcopy' EXIT

openssl ecparam -name prime256v1 -genkey -noout | grep -v '^-' | tr -d '\n' | pbcopy
echo "The new key is on your clipboard. In the Passwords app, click +, call it \"SotaHub update key\", paste it as the password and save."
printf 'Then copy it from there again and paste it here, to see that it was saved (nothing appears): '
stty -echo
read -r key
stty echo
echo

public=$(printf -- '-----BEGIN EC PRIVATE KEY-----\n%s\n-----END EC PRIVATE KEY-----\n' "$(printf %s "$key" | fold -w 64)" |
    openssl ec -pubout 2> /dev/null | grep -v '^-' | tr -d '\n')
[ -n "$public" ] || { echo "That isn't the key. Delete it in the Passwords app and start again."; exit 1; }
echo "It works. This is the public half, which goes into SotaHub and isn't secret:"
echo "$public"
