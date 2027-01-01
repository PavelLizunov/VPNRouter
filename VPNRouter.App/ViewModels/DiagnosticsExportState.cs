using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VPNRouter.App.Services;
using VPNRouter.Core.Localization;

namespace VPNRouter.App.ViewModels;

/// <summary>One transient receipt shared by the wizard and the main window.</summary>
public sealed partial class DiagnosticsExportState : ObservableObject
{
    private string? _archive;
    private int _warnings;
    private bool _cannotReveal;
    private bool _failed;

    internal Func<string, bool> Reveal { get; set; } = path =>
    {
        if (!File.Exists(path) || !Path.IsPathFullyQualified(path)) return false;
        using var process = Process.Start(FileManagerHelper.BuildRevealStartInfo(path));
        return process != null;
    };

    public bool HasArchive => _archive != null;
    public bool IsVisible => HasArchive || _failed;
    public bool HasWarning => _warnings > 0 || _cannotReveal;
    public bool Failed => _failed;
    public string FolderLabel => Strings.OpenFolder;
    public string CloseLabel => Strings.TipDismiss;
    public string? FullPath => _archive;
    public string? Location => _cannotReveal ? _archive : Path.GetFileName(_archive);
    public string Summary => _failed ? Strings.DiagnosticsArchiveFailed :
        _warnings == 0 ? Strings.DiagnosticsArchiveReady : Strings.DiagnosticsArchiveIncomplete(_warnings);
    public string? FolderError => _cannotReveal ? Strings.DiagnosticsFolderFailed : null;

    internal void RefreshLabels() => OnPropertyChanged(string.Empty);

    internal void Complete(string path, int warnings)
    {
        _archive = path;
        _warnings = warnings;
        _failed = false;
        OpenFolder();
    }

    internal void ReportFailure()
    {
        _archive = null;
        _warnings = 0;
        _cannotReveal = false;
        _failed = true;
        RefreshLabels();
    }

    [RelayCommand]
    private void OpenFolder()
    {
        if (_archive == null) return;
        try { _cannotReveal = !Reveal(_archive); }
        catch { _cannotReveal = true; }
        RefreshLabels();
    }

    [RelayCommand]
    internal void Dismiss()
    {
        _archive = null;
        _warnings = 0;
        _cannotReveal = false;
        _failed = false;
        RefreshLabels();
    }
}
