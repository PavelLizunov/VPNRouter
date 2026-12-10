package main

import (
	"debug/buildinfo"
	"os"
	"path/filepath"
	"runtime/debug"
	"strings"
	"testing"
	"time"
)

func TestCheckIntegrity_EmptyDir(t *testing.T) {
	rep := CheckIntegrity(t.TempDir())
	if !rep.Mismatched || len(rep.Hashes) != 0 || len(rep.Failures) != len(expectedDlls)+len(appHosts)+2 {
		t.Fatalf("missing payload must fail verification: %+v", rep)
	}
}

func TestCheckPayload_RejectsMissingInvalidAndMixedNativeExecutables(t *testing.T) {
	for _, scenario := range []string{"matching", "missing", "invalid-image", "old-version", "engine-missing"} {
		t.Run(scenario, func(t *testing.T) {
			dir := t.TempDir()
			fixture, err := os.Executable()
			if err != nil {
				t.Fatal(err)
			}
			for _, name := range append(append([]string{}, appHosts...), "sing-box.exe") {
				if name == "VPNRouter.Service.exe" && scenario == "missing" || name == "sing-box.exe" && scenario == "engine-missing" {
					continue
				}
				path := filepath.Join(dir, name)
				if name == "VPNRouter.Service.exe" && scenario == "invalid-image" {
					if err := os.WriteFile(path, []byte("not a Windows executable"), 0644); err != nil {
						t.Fatal(err)
					}
				} else if err := copyFile(fixture, path); err != nil {
					t.Fatal(err)
				}
			}
			readVersion := func(path string) (string, error) {
				if filepath.Base(path) == "VPNRouter.Service.exe" && scenario == "old-version" {
					return "2.51.0+old", nil
				}
				return "2.52.0+current", nil
			}
			rep := checkPayload(dir, readVersion, checkNativeExecutable)
			if rep.Mismatched != (scenario != "matching") {
				t.Fatalf("unexpected integrity result: %+v", rep)
			}
		})
	}
}

func TestCheckEngineVersion_RejectsAnotherSingBoxRelease(t *testing.T) {
	engine := &buildinfo.BuildInfo{
		Path: "github.com/sagernet/sing-box/cmd/sing-box",
		Main: debug.Module{Path: "github.com/sagernet/sing-box", Version: "v1.14.7-vpnctl.1"},
	}
	if err := checkEngineVersion(engine, "v1.14.7-vpnctl.1"); err != nil {
		t.Fatal(err)
	}
	if err := checkEngineVersion(engine, "v1.14.7-vpnctl.2"); err == nil || !strings.Contains(err.Error(), engine.Main.Version) {
		t.Fatalf("expected a sing-box version mismatch, got %v", err)
	}
}

func TestExtractHash(t *testing.T) {
	cases := []struct {
		in   string
		want string
	}{
		{"1.0.0+f3da9a3", "f3da9a3"},
		{"1.0.0+6cb40e80a5cd717aec077962e4af3fea43640610", "6cb40e80a5cd717aec077962e4af3fea43640610"},
		{"2.31.9-r1", "2.31.9-r1"},
		{"", ""},
		{"1.0.0+", "1.0.0+"},
		{"  1.0.0+abc  ", "abc"},
	}
	for _, c := range cases {
		got := extractHash(c.in)
		if got != c.want {
			t.Errorf("extractHash(%q) = %q, want %q", c.in, got, c.want)
		}
	}
}

func TestRecentRepair_NoMarker(t *testing.T) {
	clearMarker()
	if recentRepair() {
		t.Errorf("expected no recent repair when marker absent")
	}
}

func TestRecentRepair_FreshMarker(t *testing.T) {
	clearMarker()
	defer clearMarker()
	touchMarker()
	if !recentRepair() {
		t.Errorf("expected recent repair right after touchMarker")
	}
}

func TestRecentRepair_OldMarker(t *testing.T) {
	clearMarker()
	defer clearMarker()
	touchMarker()
	old := time.Now().Add(-11 * time.Minute)
	if err := os.Chtimes(markerPath(), old, old); err != nil {
		t.Fatalf("Chtimes: %v", err)
	}
	if recentRepair() {
		t.Errorf("expected NOT recent for marker 11 min old")
	}
}

func TestReadProductVersion_NotFound(t *testing.T) {
	tmp := t.TempDir()
	v, err := readProductVersion(filepath.Join(tmp, "does-not-exist.dll"))
	if err != nil {
		t.Errorf("expected nil error for missing file, got: %v", err)
	}
	if v != "" {
		t.Errorf("expected empty version for missing file, got: %q", v)
	}
}

func TestReadProductVersion_RealAppDll(t *testing.T) {
	candidates := []string{
		os.Getenv("VPNROUTER_TEST_APP_DIR"),
		`C:\Program Files\VPNRouter\app`,
		`C:\Program Files (x86)\VPNRouter\app`,
	}
	var realDir string
	for _, c := range candidates {
		if c == "" {
			continue
		}
		if _, err := os.Stat(filepath.Join(c, "VPNRouter.Core.dll")); err == nil {
			realDir = c
			break
		}
	}
	if realDir == "" {
		t.Skip("no real install found (set VPNROUTER_TEST_APP_DIR to override)")
	}

	rep := CheckIntegrity(realDir)
	t.Logf("integrity report: %+v", rep)
	if len(rep.Hashes) < 2 {
		t.Errorf("expected ≥2 readable DLLs in real install, got %d: %v",
			len(rep.Hashes), rep.Hashes)
	}
}

func TestIsPrerelease(t *testing.T) {
	original := ChannelHint
	defer func() { ChannelHint = original }()

	cases := []struct {
		hint string
		want bool
	}{
		{"stable", false},
		{"prerelease", true},
		{"PRERELEASE", true},
		{" prerelease ", true},
		{"", false},
		{"unknown", false},
	}
	for _, c := range cases {
		ChannelHint = c.hint
		if got := IsPrerelease(); got != c.want {
			t.Errorf("ChannelHint=%q IsPrerelease()=%v, want %v", c.hint, got, c.want)
		}
	}
}
