#!/bin/bash
# Install the two ends inside a disposable, single-tenant KVM guest.
set -euo pipefail
test "$(hostname)" = perf-lab
test "$(id -u)" = 0
here="$(cd "$(dirname "$0")" && pwd)"
if [[ ${1:-} == down ]]; then
    for name in fa-client fa-peer; do
        if ip netns list | grep -q "^$name\b"; then
            ip netns pids "$name" | xargs -r kill
            ip netns del "$name"
        fi
    done
    rm -f /run/first-action-lab
    exit
fi
for name in fa-client fa-peer; do
    ip netns add "$name"
    ip -n "$name" link set lo up
done
ip link add fap type veth peer name fac
ip link set fap netns fa-peer
ip link set fac netns fa-client
ip -n fa-client addr add 192.168.121.1/30 dev fac
ip -n fa-peer addr add 192.168.121.2/30 dev fap
ip -n fa-client link set fac up
ip -n fa-peer link set fap up
ip -n fa-client route add default via 192.168.121.2
ip -n fa-peer addr add 203.0.113.77/32 dev lo
# Only the proxy, running on the peer, can access the echo service.
ip netns exec fa-peer iptables -I INPUT -i fap -d 203.0.113.77 -j REJECT
touch /run/first-action-lab
