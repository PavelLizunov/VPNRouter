package main

import (
	"os"
	"path/filepath"
	"strings"
	"testing"
)

func TestApplyBootstrap_RetainsStageAfterPartialCopyAndRetries(t *testing.T) {
	dir, stage := makeBootstrapFixture(t)
	blockedTarget := filepath.Join(dir, "second.exe")
	if err := os.Mkdir(blockedTarget, 0755); err != nil {
		t.Fatal(err)
	}

	verify := func(string) IntegrityReport { return IntegrityReport{} }
	err := applyBootstrap(dir, stage, copyFile, func(string) IntegrityReport {
		t.Fatal("partial copy must fail before integrity validation")
		return IntegrityReport{}
	})
	if err == nil || !strings.Contains(err.Error(), "bootstrap copy failed") {
		t.Fatalf("expected copy failure, got %v", err)
	}
	assertBootstrapFiles(t, stage)
	if _, err := os.Stat(filepath.Join(dir, "first.dll")); err != nil {
		t.Fatalf("expected the first file to have been copied: %v", err)
	}

	if err := os.Remove(blockedTarget); err != nil {
		t.Fatal(err)
	}
	if err := applyBootstrap(dir, stage, copyFile, verify); err != nil {
		t.Fatal(err)
	}
	assertBootstrapFiles(t, dir)
	if _, err := os.Stat(stage); !os.IsNotExist(err) {
		t.Fatalf("expected cleanup after a successful retry, got %v", err)
	}
}

func TestApplyBootstrap_RetainsStageAfterFailedIntegrityCheck(t *testing.T) {
	dir, stage := makeBootstrapFixture(t)
	err := applyBootstrap(dir, stage, copyFile, func(dest string) IntegrityReport {
		assertBootstrapFiles(t, dest)
		return IntegrityReport{Mismatched: true, Failures: []string{"wrong native version"}}
	})
	if err == nil || !strings.Contains(err.Error(), "wrong native version") {
		t.Fatalf("expected integrity failure, got %v", err)
	}
	assertBootstrapFiles(t, stage)
}

func makeBootstrapFixture(t *testing.T) (string, string) {
	t.Helper()
	dir := t.TempDir()
	stage := filepath.Join(dir, "_bootstrap")
	if err := os.Mkdir(stage, 0755); err != nil {
		t.Fatal(err)
	}
	for _, name := range []string{"first.dll", "second.exe"} {
		if err := os.WriteFile(filepath.Join(stage, name), []byte(name), 0644); err != nil {
			t.Fatal(err)
		}
	}
	return dir, stage
}

func assertBootstrapFiles(t *testing.T, dir string) {
	t.Helper()
	for _, name := range []string{"first.dll", "second.exe"} {
		got, err := os.ReadFile(filepath.Join(dir, name))
		if err != nil || string(got) != name {
			t.Fatalf("%s in %s: got %q, %v", name, dir, got, err)
		}
	}
}
