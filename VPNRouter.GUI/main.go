package main

import (
	"context"
	"fmt"
	"io"
	"os"
	"os/exec"
	"path/filepath"
	"strings"
	"syscall"
	"time"
)

const (
	bootstrapWaitParentMaxSeconds = 30
	bootstrapPostParentDelayMs    = 750
	copyAttempts                  = 5
	copyAttemptWait               = 500 * time.Millisecond
)

const trampolineRepairDeadline = 5 * time.Minute

func main() {
	self, err := os.Executable()
	if err != nil {
		os.Exit(1)
	}
	dir := filepath.Dir(self)

	trampolineLog := filepath.Join(os.TempDir(), "vpnrouter-trampoline.log")
	logFile, _ := os.OpenFile(trampolineLog,
		os.O_APPEND|os.O_CREATE|os.O_WRONLY, 0644)
	if logFile != nil {
		defer logFile.Close()
	}
	logf := func(format string, args ...interface{}) {
		if logFile == nil {
			return
		}
		fmt.Fprintf(logFile, "[%s] %s\n",
			time.Now().UTC().Format("2006-01-02 15:04:05"),
			fmt.Sprintf(format, args...))
	}
	logf("trampoline start dir=%s channel=%s", dir, ChannelHint)

	bootstrapDir := filepath.Join(dir, "_bootstrap")
	if _, err := os.Stat(bootstrapDir); err == nil {
		logPath := filepath.Join(os.TempDir(), "vpnrouter-bootstrap.log")
		if err := runBootstrap(dir, bootstrapDir, logPath); err != nil {
			logf("bootstrap failed: %v", err)
			os.Exit(4)
		}
	} else if !os.IsNotExist(err) {
		logf("could not inspect bootstrap staging: %v", err)
		os.Exit(4)
	}

	rep := CheckIntegrity(dir)
	logf("integrity hashes=%v failures=%v mismatched=%v",
		rep.Hashes, rep.Failures, rep.Mismatched)

	if rep.Mismatched {
		if recentRepair() {
			logf("integrity mismatch remains during repair cooldown (%v); stopping", RepairCooldown)
			os.Exit(4)
		} else {
			logf("mismatch confirmed; running repair (prerelease=%v)", IsPrerelease())
			touchMarker()
			elapsed, runErr := RunRepair(dir, IsPrerelease(), trampolineRepairDeadline)
			if runErr != nil {
				logf("repair returned error after %v: %v", elapsed, runErr)
			} else {
				logf("repair returned ok in %v", elapsed)
			}
			// The repair installer replaces this launcher and starts the repaired application.
			if runErr != nil {
				os.Exit(4)
			}
			return
		}
	}

	target := filepath.Join(dir, "VPNRouter.App.exe")
	if _, err := os.Stat(target); err != nil {
		logf("App.exe missing at %s, exiting (CLR error path)", target)
		os.Exit(2)
	}

	cmd := exec.Command(target, os.Args[1:]...)
	cmd.Dir = dir
	cmd.SysProcAttr = &syscall.SysProcAttr{
		HideWindow:    false,
		CreationFlags: 0x00000008,
	}
	if err := cmd.Start(); err != nil {
		logf("CreateProcess App.exe failed: %v", err)
		os.Exit(3)
	}
	logf("App.exe launched pid=%d", cmd.Process.Pid)
	os.Exit(0)
}

func runBootstrap(dir, bootstrapDir, logPath string) error {
	logFile, _ := os.OpenFile(logPath, os.O_APPEND|os.O_CREATE|os.O_WRONLY, 0644)
	if logFile != nil {
		defer logFile.Close()
		fmt.Fprintf(logFile, "[%s] vpnrouter-bootstrap start, dir=%s\n",
			time.Now().UTC().Format("15:04:05"), dir)
	}
	logf := func(format string, args ...interface{}) {
		if logFile != nil {
			line := fmt.Sprintf(format, args...)
			fmt.Fprintf(logFile, "[%s] %s\n",
				time.Now().UTC().Format("15:04:05"), line)
		}
	}

	logf("waiting for VPNRouter.App.exe to exit (max %ds)", bootstrapWaitParentMaxSeconds)
	deadline := time.Now().Add(time.Duration(bootstrapWaitParentMaxSeconds) * time.Second)
	parentGone := false
	for time.Now().Before(deadline) {
		if !isProcessRunning("VPNRouter.App.exe") {
			parentGone = true
			break
		}
		time.Sleep(200 * time.Millisecond)
	}
	if !parentGone {
		logf("WARNING: VPNRouter.App.exe still running after %ds, proceeding anyway",
			bootstrapWaitParentMaxSeconds)
	} else {
		logf("parent gone, sleeping %dms before file copy", bootstrapPostParentDelayMs)
		time.Sleep(time.Duration(bootstrapPostParentDelayMs) * time.Millisecond)
	}

	staged := checkPayload(bootstrapDir, readProductVersion, checkBundledEngine)
	if staged.Mismatched {
		return fmt.Errorf("bootstrap staging failed integrity validation: %v", staged.Failures)
	}

	logf("copying _bootstrap/* over %s", dir)
	if err := applyBootstrap(dir, bootstrapDir, copyFileWithRetry, CheckIntegrity); err != nil {
		logf("%v", err)
		return err
	}
	logf("bootstrap cleanup done; relaunching App.exe")
	return nil
}

func applyBootstrap(dir, bootstrapDir string, copyFile func(string, string) error,
	verify func(string) IntegrityReport) error {
	if err := filepath.Walk(bootstrapDir, func(srcPath string, info os.FileInfo, walkErr error) error {
		if walkErr != nil {
			return walkErr
		}
		relPath, err := filepath.Rel(bootstrapDir, srcPath)
		if err != nil || relPath == "." {
			return err
		}
		destPath := filepath.Join(dir, relPath)
		if info.IsDir() {
			return os.MkdirAll(destPath, 0755)
		}
		return copyFile(srcPath, destPath)
	}); err != nil {
		return fmt.Errorf("bootstrap copy failed: %w", err)
	}

	if result := verify(dir); result.Mismatched {
		return fmt.Errorf("installed bootstrap payload failed integrity validation: %v", result.Failures)
	}
	if err := os.RemoveAll(bootstrapDir); err != nil {
		return fmt.Errorf("cleanup _bootstrap: %w", err)
	}
	return nil
}

func copyFileWithRetry(src, dst string) error {
	var lastErr error
	for attempt := 0; attempt < copyAttempts; attempt++ {
		if err := copyFile(src, dst); err == nil {
			return nil
		} else {
			lastErr = err
		}
		time.Sleep(copyAttemptWait)
	}
	return lastErr
}

func copyFile(src, dst string) error {
	s, err := os.Open(src)
	if err != nil {
		return err
	}
	defer s.Close()

	if err := os.MkdirAll(filepath.Dir(dst), 0755); err != nil {
		return err
	}

	d, err := os.OpenFile(dst, os.O_WRONLY|os.O_CREATE|os.O_TRUNC, 0644)
	if err != nil {
		return err
	}
	if _, err := io.Copy(d, s); err != nil {
		d.Close()
		return err
	}
	if err := d.Sync(); err != nil {
		d.Close()
		return err
	}
	return d.Close()
}

func isProcessRunning(name string) bool {
	system, err := systemDirectory()
	if err != nil {
		return false
	}
	cmd := windowsSystemCommand(context.Background(), system, "tasklist.exe", "/FI", "IMAGENAME eq "+name, "/NH", "/FO", "CSV")
	out, err := cmd.Output()
	if err != nil {
		return false
	}
	return strings.Contains(strings.ToLower(string(out)), strings.ToLower(name))
}
