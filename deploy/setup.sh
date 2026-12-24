#!/usr/bin/env bash
# Serverda bir marta: GitHub Actions uchun alohida SSH kalit yaratadi va ikkita secret qiymatini ko'rsatadi.
# Qayta ishga tushirilsa, eski kalit bekor bo'ladi.
set -euo pipefail

root=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
marker=ticket-radar-github-actions

[ -f "$root/.env" ] || { echo "XATO: $root/.env topilmadi" >&2; exit 1; }

token=$(curl -fs -m 3 -X PUT http://169.254.169.254/latest/api/token -H 'X-aws-ec2-metadata-token-ttl-seconds: 60' || true)
address=$(curl -fs -m 3 -H "X-aws-ec2-metadata-token: $token" http://169.254.169.254/latest/meta-data/public-ipv4 || true)
address=${1:-$address}
[ -n "$address" ] || { echo "XATO: server IP manzilini qo'shib yozing: deploy/setup.sh 1.2.3.4" >&2; exit 1; }

work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
ssh-keygen -q -t ed25519 -N '' -C "$marker" -f "$work/key"

mkdir -p ~/.ssh
chmod 700 ~/.ssh
touch ~/.ssh/authorized_keys
chmod 600 ~/.ssh/authorized_keys
# Every other key stays. This one can only start deploy.sh: no shell, no forwarding.
sed -i "/ $marker\$/d" ~/.ssh/authorized_keys
[ -z "$(tail -c 1 ~/.ssh/authorized_keys)" ] || echo >> ~/.ssh/authorized_keys
printf 'restrict,command="%s/deploy/deploy.sh" %s\n' "$root" "$(cat "$work/key.pub")" >> ~/.ssh/authorized_keys

cat <<TEXT

Tayyor. Ikkita qiymatni GitHub'ga qo'shing, boshqa hech qayerga yubormang:
https://github.com/Egamberdiyev03/ticket-radar/settings/secrets/actions

1) Name: DEPLOY_KNOWN_HOSTS
   Secret (bitta qator):

$address $(cut -d ' ' -f 1,2 /etc/ssh/ssh_host_ed25519_key.pub)

2) Name: DEPLOY_SSH_KEY
   Secret (BEGIN va END qatorlari bilan birga):

$(cat "$work/key")

Kalit serverda saqlanmadi. Yo'qotsangiz, shu buyruqni qayta ishga tushiring.
TEXT
