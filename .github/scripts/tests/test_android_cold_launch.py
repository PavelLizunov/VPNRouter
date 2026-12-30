"""Exercise the API 23 launch gate with synthetic shell responses only."""

import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest


SCRIPT = Path(__file__).resolve().parents[3] / "tools/android-leak-test/check-launch.sh"
PACKAGE = "com.ninitux.vpnrouter"
ACTIVITY = "crc123.MainActivity"
COMPONENT = f"{PACKAGE}/{ACTIVITY}"
WINDOW = f"""  Window #2 Window{{abcd u0 {COMPONENT}}}:
    mDrawState=HAS_DRAWN mLastHidden=false
  Window #1 Window{{1234 u0 SystemUI}}:
    mDrawState=HAS_DRAWN mLastHidden=false
  mCurrentFocus=Window{{abcd u0 {COMPONENT}}}
"""


@unittest.skipUnless(sys.platform == "linux", "The emulator job uses Linux")
class AndroidColdLaunchTests(unittest.TestCase):
    def check_launch(self, expected, **responses):
        with tempfile.TemporaryDirectory() as root:
            def executable(name, script):
                path = Path(root, name)
                path.parent.mkdir(parents=True, exist_ok=True)
                path.write_text("#!/bin/bash\n" + script)
                path.chmod(0o755)

            executable("build-tools/36/aapt", f"""echo "launchable-activity: name='{ACTIVITY}'" """)
            executable("sleep", "exit 0")
            executable("adb", r"""
case "$*" in
    "shell getprop "*) echo 23 ;;
    "shell pm path "*) echo package:/data/app/test/base.apk ;;
    "install "*) echo Success ;;
    "shell am force-stop "*|"logcat -c"|"logcat -b events -c") ;;
    "shell am start "*)
        echo started >> starts
        printf 'Status: %s\r\nActivity: %s\r\n' "$STATUS" "$COMPONENT" ;;
    "shell dumpsys window windows")
        if [[ -e observed ]]; then echo "$NEXT"; else touch observed; echo "$FIRST"; fi ;;
    "logcat -b events -d "*) echo "$EVENTS" ;;
    "logcat -d "*) echo "$FRAMES" ;;
    *) exit 1 ;;
esac
""")
            env = dict(PATH=root + os.pathsep + os.environ["PATH"], ANDROID_HOME=root,
                       FIRST=WINDOW, NEXT=WINDOW, STATUS="ok", EVENTS="", COMPONENT=COMPONENT,
                       FRAMES="Android 6 frame clock delivered two callbacks")
            result = subprocess.run(["bash", SCRIPT, "test.apk"], cwd=root, env=env | responses,
                                    capture_output=True, text=True, timeout=10)
            self.assertEqual(Path(root, "starts").read_text(), "started\n")
            self.assertEqual(result.returncode == 0, expected, result.stdout + result.stderr)

    def test_immediate_and_delayed_draw(self):
        self.check_launch(True)
        self.check_launch(True, STATUS="timeout", FIRST="  mCurrentFocus=null")

    def test_timeout_or_ok_alone_never_passes(self):
        for bad in (dict(STATUS="error"), dict(STATUS="ok\nStatus: timeout"), dict(COMPONENT="other"),
                    dict(STATUS="timeout", FIRST="", NEXT=""), dict(FRAMES=""), dict(EVENTS=f"[0,42,{PACKAGE}]"),
                    dict(NEXT=WINDOW.replace("abcd", "ffff")), dict(NEXT=WINDOW.replace("HAS_DRAWN", "DRAW_PENDING", 1)),
                    dict(NEXT=WINDOW.replace("mLastHidden=false", "mLastHidden=true", 1)),
                    dict(NEXT=WINDOW.replace("mCurrentFocus=Window{abcd", "mCurrentFocus=Window{1234"))):
            with self.subTest(bad=bad):
                self.check_launch(False, **bad)
