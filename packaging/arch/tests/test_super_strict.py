"""Check the root broker without touching the caller's firewall or state."""
import contextlib
import io
from pathlib import Path
import runpy
import tempfile
import unittest
from unittest import mock

ARCH = Path(__file__).resolve().parents[1]
guard = runpy.run_path(str(ARCH / "vpnrouter-super-strict"))
process = guard["process"]
parse = guard["parse_request"]
policy = guard["policy"]


class SuperStrictTests(unittest.TestCase):
    def test_rejects_untrusted_syntax_and_unscoped_permissions(self):
        for invalid in ("release", "apply lo 1", "apply x;flush 0", "apply nope 2",
                        "apply dev 1\nflush ruleset", "apply dev 0\ntcp 0.0.0.0 1 2",
                        "apply dev 1\nudp fe80::1%eth0 53 53", "apply dev 0\nicmp 1.2.3.4 8 8",
                        "apply dev 0\ntcp 1.2.3.4 0 443", "apply dev 0\ntcp 1.2.3.4 443 65536",
                        "apply dev 0\nudp 1.2.3.4 5000 4000", "apply dev 0\n" + "tcp 1.2.3.4 1 1\n" * 513):
            with self.subTest(invalid=invalid[:30]), self.assertRaises(ValueError):
                parse(invalid)
        for invalid in ("a/b", "a&name=x", "a\r\nheader", "a" * 64, ""):
            with self.assertRaises(ValueError):
                guard["resolve"](invalid)

    def test_policy_only_opens_marked_endpoints_and_tun(self):
        rules = policy(*parse("apply VPNRouter-TUN 0\ntcp 203.0.113.10 443 443\nudp 2001:db8::1 20000 20500"))
        self.assertEqual(rules.count("policy drop"), 4)
        self.assertIn("chain bridge vpnrouter_ss_br forward", rules)
        self.assertIn('forward oifname "VPNRouter-TUN" meta oiftype 65534 meta nfproto ipv4 accept', rules)
        self.assertIn('forward iifname "VPNRouter-TUN" meta iiftype 65534 meta nfproto ipv4 ct state established,related', rules)
        self.assertIn(f"output ip daddr 203.0.113.10 tcp dport 443 meta mark {0x565052} accept", rules)
        self.assertIn(f"output ip6 daddr 2001:db8::1 udp dport 20000-20500 meta mark {0x565052} accept", rules)
        self.assertNotIn("dport 53 ", rules)
        self.assertNotIn("output ct state", rules)
        self.assertNotIn("192.168.", rules)
        self.assertNotIn("rule bridge", rules)
        self.assertNotIn("VPNRouter-TUN", policy())
        self.assertNotIn("203.0.113.10", policy())

    def test_persistent_guard_owner_and_disconnect(self):
        with tempfile.TemporaryDirectory() as tmp, contextlib.redirect_stdout(io.StringIO()):
            owner = Path(tmp) / "owner"
            nft = mock.Mock()
            with mock.patch.dict(process.__globals__, OWNER=owner, DIGEST=Path(tmp) / "digest",
                                 nft=nft, fingerprint=lambda: "installed"):
                self.assertEqual(process("boot", "0"), "inactive")
                nft.assert_not_called()
                self.assertEqual(process("apply tun0 1\ntcp 192.0.2.1 443 443", "1000"), "verified")
                self.assertEqual(owner.read_text(), "1000")
                self.assertEqual(owner.stat().st_mode & 0o777, 0o600)
                with self.assertRaises(PermissionError):
                    process("release", "1001")
                self.assertEqual(process("boot", "0"), "verified")
                self.assertNotIn("192.0.2.1", nft.call_args.kwargs["batch"])
                self.assertEqual(process("verify", "1000"), "verified")
                self.assertEqual(process("release", "1000"), "released")
                self.assertFalse(owner.exists())
                self.assertEqual(process("boot", "0"), "inactive")

    def test_package_grant_cannot_run_nft_or_choose_helper_arguments(self):
        self.assertEqual((ARCH / "vpnrouter-super-strict.sudoers").read_text().strip(),
                         '%wheel ALL=(root) NOPASSWD: /usr/lib/vpnrouter/super-strict ""')
        unit = (ARCH / "vpnrouter-super-strict.service").read_text()
        self.assertIn("Before=network-pre.target", unit)
        self.assertIn("ExecStart=/usr/lib/vpnrouter/super-strict --boot", unit)
        self.assertNotIn("ExecStop", unit)
