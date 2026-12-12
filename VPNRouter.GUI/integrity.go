package main

import (
	"debug/buildinfo"
	"debug/pe"
	"fmt"
	"os"
	"path/filepath"
	"strings"
	"syscall"
	"unsafe"
)

var expectedDlls = []string{
	"VPNRouter.App.dll",
	"VPNRouter.Core.dll",
	"VPNRouter.CLI.dll",
	"VPNRouter.Service.dll",
}

var appHosts = []string{
	"VPNRouter.App.exe",
	"VPNRouter.CLI.exe",
	"VPNRouter.Service.exe",
}

// Set from the same version used to acquire the release engine by build.ps1.
// Local engine overrides still have to be native Windows executables.
var ExpectedSingBoxVersion string

type IntegrityReport struct {
	Hashes      map[string]string
	RawVersions map[string]string
	Mismatched  bool
	Failures    []string
}

func CheckIntegrity(dir string) IntegrityReport {
	rep := checkPayload(dir, readProductVersion, checkBundledEngine)
	if err := checkNativeExecutable(filepath.Join(dir, "VPNRouter.GUI.exe")); err != nil {
		rep.reject("VPNRouter.GUI.exe", err)
	}
	return rep
}

func checkPayload(dir string, readVersion func(string) (string, error), checkEngine func(string) error) IntegrityReport {
	rep := IntegrityReport{
		Hashes:      make(map[string]string),
		RawVersions: make(map[string]string),
	}
	for _, name := range expectedDlls {
		rep.checkVersion(dir, name, readVersion)
	}
	for _, name := range appHosts {
		path := filepath.Join(dir, name)
		if err := checkNativeExecutable(path); err != nil {
			rep.reject(name, err)
			continue
		}
		rep.checkVersion(dir, name, readVersion)
	}
	if err := checkEngine(filepath.Join(dir, "sing-box.exe")); err != nil {
		rep.reject("sing-box.exe", err)
	}
	// All VPNRouter DLLs and app hosts must come from the same source revision.
	for _, hash := range rep.Hashes {
		if hash != rep.Hashes["VPNRouter.App.dll"] {
			rep.reject("VPNRouter payload", fmt.Errorf("mixed product versions: %v", rep.RawVersions))
			break
		}
	}
	return rep
}

func (rep *IntegrityReport) checkVersion(dir, name string, readVersion func(string) (string, error)) {
	v, err := readVersion(filepath.Join(dir, name))
	if err != nil {
		rep.reject(name, err)
		return
	}
	hash := extractHash(v)
	if hash == "" {
		rep.reject(name, fmt.Errorf("missing product version"))
		return
	}
	rep.RawVersions[name] = v
	rep.Hashes[name] = hash
}

func (rep *IntegrityReport) reject(name string, err error) {
	rep.Mismatched = true
	rep.Failures = append(rep.Failures, fmt.Sprintf("%s: %v", name, err))
}

func checkNativeExecutable(path string) error {
	f, err := os.Open(path)
	if err != nil {
		return err
	}
	defer f.Close()
	var signature [2]byte
	if _, err := f.ReadAt(signature[:], 0); err != nil {
		return err
	}
	if signature != [2]byte{'M', 'Z'} {
		return fmt.Errorf("expected a Windows executable")
	}
	image, err := pe.NewFile(f)
	if err != nil {
		return err
	}
	defer image.Close()
	header, ok := image.OptionalHeader.(*pe.OptionalHeader64)
	if !ok || header.AddressOfEntryPoint == 0 || len(image.Sections) == 0 || image.Machine != pe.IMAGE_FILE_MACHINE_AMD64 ||
		image.Characteristics&(pe.IMAGE_FILE_EXECUTABLE_IMAGE|pe.IMAGE_FILE_DLL) != pe.IMAGE_FILE_EXECUTABLE_IMAGE {
		return fmt.Errorf("expected an x64 Windows executable")
	}
	return nil
}

func checkBundledEngine(path string) error {
	if err := checkNativeExecutable(path); err != nil {
		return err
	}
	if ExpectedSingBoxVersion == "" {
		return nil
	}
	info, err := buildinfo.ReadFile(path)
	if err != nil {
		return err
	}
	return checkEngineVersion(info, ExpectedSingBoxVersion)
}

func checkEngineVersion(info *buildinfo.BuildInfo, expected string) error {
	if info.Path != "github.com/sagernet/sing-box/cmd/sing-box" ||
		info.Main.Path != "github.com/sagernet/sing-box" || info.Main.Version != expected {
		return fmt.Errorf("expected bundled sing-box %s, got %s %s", expected, info.Path, info.Main.Version)
	}
	return nil
}

func extractHash(productVersion string) string {
	idx := strings.IndexByte(productVersion, '+')
	if idx < 0 || idx+1 >= len(productVersion) {
		return strings.TrimSpace(productVersion)
	}
	return strings.TrimSpace(productVersion[idx+1:])
}

var (
	modVersion                  = syscall.NewLazyDLL("version.dll")
	procGetFileVersionInfoSizeW = modVersion.NewProc("GetFileVersionInfoSizeW")
	procGetFileVersionInfoW     = modVersion.NewProc("GetFileVersionInfoW")
	procVerQueryValueW          = modVersion.NewProc("VerQueryValueW")
)

func readProductVersion(path string) (string, error) {
	pathPtr, err := syscall.UTF16PtrFromString(path)
	if err != nil {
		return "", err
	}

	var dummy uint32
	sizeRet, _, _ := procGetFileVersionInfoSizeW.Call(
		uintptr(unsafe.Pointer(pathPtr)),
		uintptr(unsafe.Pointer(&dummy)),
	)
	size := uint32(sizeRet)
	if size == 0 {
		return "", nil
	}

	buf := make([]byte, size)
	rc, _, _ := procGetFileVersionInfoW.Call(
		uintptr(unsafe.Pointer(pathPtr)),
		0,
		uintptr(size),
		uintptr(unsafe.Pointer(&buf[0])),
	)
	if rc == 0 {
		return "", nil
	}

	transKey, _ := syscall.UTF16PtrFromString(`\VarFileInfo\Translation`)
	var transPtr unsafe.Pointer
	var transLen uint32
	rc, _, _ = procVerQueryValueW.Call(
		uintptr(unsafe.Pointer(&buf[0])),
		uintptr(unsafe.Pointer(transKey)),
		uintptr(unsafe.Pointer(&transPtr)),
		uintptr(unsafe.Pointer(&transLen)),
	)
	if rc == 0 || transLen < 4 {
		return "", nil
	}

	type translation struct {
		Lang     uint16
		CodePage uint16
	}
	trans := (*translation)(transPtr)

	queryStr := fmt.Sprintf(`\StringFileInfo\%04x%04x\ProductVersion`,
		trans.Lang, trans.CodePage)
	queryPtr, _ := syscall.UTF16PtrFromString(queryStr)
	var valPtr unsafe.Pointer
	var valLen uint32
	rc, _, _ = procVerQueryValueW.Call(
		uintptr(unsafe.Pointer(&buf[0])),
		uintptr(unsafe.Pointer(queryPtr)),
		uintptr(unsafe.Pointer(&valPtr)),
		uintptr(unsafe.Pointer(&valLen)),
	)
	if rc == 0 || valLen == 0 {
		return "", nil
	}

	utf16Slice := unsafe.Slice((*uint16)(valPtr), int(valLen))
	return strings.TrimRight(syscall.UTF16ToString(utf16Slice), "\x00 \t\r\n"),
		nil
}

var ChannelHint = "stable"

func IsPrerelease() bool {
	return strings.EqualFold(strings.TrimSpace(ChannelHint), "prerelease")
}
