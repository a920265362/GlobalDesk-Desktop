#!/usr/bin/env bash
set -euo pipefail

# The Windows UI test records the arguments from the real card click.
read -r -a app_args <<< "$GLOBALDESK_TEST_SSH_ARGS"
[[ "${app_args[*]}" == "-p 32657 -l $(id -un) -- 127.0.0.1" ]]
test_dir=$(mktemp -d "$HOME/globaldesk-ssh-test.XXXXXX")
cleanup() {
  if [[ -s "$test_dir/pid" ]]; then
    sudo kill "$(cat "$test_dir/pid")" 2>/dev/null || true
  fi
  rm -rf -- "$test_dir"
}
trap cleanup EXIT
ssh-keygen -q -t ed25519 -N '' -f "$test_dir/host"
ssh-keygen -q -t ed25519 -N '' -f "$test_dir/client"
cat >"$test_dir/sshd_config" <<EOF
ListenAddress 127.0.0.1
Port 32657
HostKey $test_dir/host
PidFile $test_dir/pid
AuthorizedKeysFile $test_dir/client.pub
AllowUsers $(id -un)
PermitRootLogin no
AuthenticationMethods publickey
PasswordAuthentication no
KbdInteractiveAuthentication no
UsePAM yes
DisableForwarding yes
EOF
if [[ ! -d /run/sshd ]]; then sudo install -d -m 755 /run/sshd; fi
sudo /usr/sbin/sshd -t -f "$test_dir/sshd_config"
sudo /usr/sbin/sshd -f "$test_dir/sshd_config" -E "$test_dir/sshd.log"
printf '[127.0.0.1]:32657 %s\n' "$(cat "$test_dir/host.pub")" > "$test_dir/known_hosts"
response=$(ssh -T -F /dev/null -o BatchMode=yes -o StrictHostKeyChecking=yes \
  -o "UserKnownHostsFile=$test_dir/known_hosts" -o IdentitiesOnly=yes \
  -i "$test_dir/client" "${app_args[@]}" <<< $'echo GLOBALDESK_SSH_SESSION_OK\nexit')
grep -Fxq GLOBALDESK_SSH_SESSION_OK <<< "$response"
echo "PASS authenticated shell on loopback Linux OpenSSH with Windows-generated connection arguments"
