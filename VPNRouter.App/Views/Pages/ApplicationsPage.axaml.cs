using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using VPNRouter.App.Localization;
using VPNRouter.App.ViewModels;

namespace VPNRouter.App.Views.Pages;

public partial class ApplicationsPage : UserControl
{
    private static readonly HashSet<string> ExcludedSystemProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Idle",
        "System",
        "Registry",
        "Memory Compression",
        "smss",
        "csrss",
        "wininit",
        "services",
        "lsass"
    };

    private MainWindowViewModel? _subscribedVm;

    public ApplicationsPage()
    {
        InitializeComponent();
        AppGroupEditor.SizeChanged += (_, e) =>
            AppEntryViewport.MaxHeight = Math.Max(60, Math.Min(e.NewSize.Height * 0.56, e.NewSize.Height - 116));
        CustomAppInput.TextChanging += (_, _) =>
        {
            AddCustomAppButton.IsEnabled = !string.IsNullOrWhiteSpace(CustomAppInput.Text);
            AppPickerError.IsVisible = false;
        };
        AddCustomAppButton.IsEnabled = !string.IsNullOrWhiteSpace(CustomAppInput.Text);

        AttachedToVisualTree += (_, _) => Bind(DataContext as MainWindowViewModel);
        DetachedFromVisualTree += (_, _) => Bind(null);
        DataContextChanged += (_, _) =>
        {
            if (this.IsAttachedToVisualTree()) Bind(DataContext as MainWindowViewModel);
        };
        Loaded += (_, _) => UpdateLocalizedStrings();
    }

    private void Bind(MainWindowViewModel? vm)
    {
        if (ReferenceEquals(_subscribedVm, vm)) return;
        InvalidatePickers();
        if (_subscribedVm != null)
        {
            _subscribedVm.PropertyChanged -= OnVmPropertyChanged;
        }

        _subscribedVm = vm;
        if (_subscribedVm != null)
        {
            _subscribedVm.PropertyChanged += OnVmPropertyChanged;
        }

        UpdateLocalizedStrings();
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainWindowViewModel.SelectedActiveAppGroup) or
            nameof(MainWindowViewModel.IsSplitTunnel) or nameof(MainWindowViewModel.IsApplying) or
            nameof(MainWindowViewModel.IsAppsTabSelected) or nameof(MainWindowViewModel.IsSimpleMode) or
            nameof(MainWindowViewModel.AppsListEditorMode)) InvalidatePickers();

        if (e.PropertyName == nameof(MainWindowViewModel.IsRussian) ||
            e.PropertyName == nameof(MainWindowViewModel.L_AddCustomAppBtn) ||
            e.PropertyName == nameof(MainWindowViewModel.L_AddAppHint))
        {
            UpdateLocalizedStrings();
        }
    }

    private void UpdateLocalizedStrings()
    {
        SetButtonLabel("BrowseExeButton", "BrowseExeLabel", Strings.BrowseExe, Strings.BrowseExeTooltip);
        SetButtonLabel("RunningProcessesButton", "RunningProcessesLabel", Strings.RunningProcesses, Strings.RunningProcessesTooltip);
    }

    private void SetButtonLabel(string buttonName, string labelName, string text, string tip)
    {
        var button = this.FindControl<Button>(buttonName);
        var label = this.FindControl<TextBlock>(labelName);
        if (label != null) label.Text = text;
        if (button == null) return;
        ToolTip.SetTip(button, tip);
        Avalonia.Automation.AutomationProperties.SetName(button, text);
    }

    private int _pickerRevision;
    private int _processRevision;
    private List<string>? _processes;
    internal Func<Task<List<string>>> QueryRunningProcesses { get; set; } = ReadProcessNamesAsync;

    private void InvalidatePickers()
    {
        ++_pickerRevision;
        _processes = null;
        RunningProcessesButton.Flyout?.Hide();
        AppPickerError.IsVisible = false;
    }

    private bool CanEdit(int revision) => revision == _pickerRevision &&
        _subscribedVm is { IsSplitTunnel: true, IsApplying: false, SelectedActiveAppGroup: not null } &&
        this.IsAttachedToVisualTree() && IsEffectivelyVisible;

    private void OnCategoryKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || !NewCategoryButton.IsEffectivelyEnabled ||
            _subscribedVm is not { } vm || !vm.AddCategoryCommand.CanExecute(null)) return;
        e.Handled = true;
        vm.AddCategoryCommand.Execute(null);
    }

    private void OnAppInputKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || !AddCustomAppButton.IsEffectivelyEnabled) return;
        e.Handled = true;
        OnAddTypedApp(sender, e);
    }

    private void OnAddTypedApp(object? sender, RoutedEventArgs e)
    {
        if (TryAddProcess(CustomAppInput.Text))
            CustomAppInput.Text = string.Empty;
    }

    private bool TryAddProcess(string? name)
    {
        if (!CanEdit(_pickerRevision)) return false;
        var vm = _subscribedVm!;
        var destination = vm.AddProcessToGroup(name);
        if (destination == null)
        {
            AppPickerError.Text = Strings.AppInvalidName;
            AppPickerError.IsVisible = true;
            AppPickerError.BringIntoView();
            return false;
        }
        AppPickerError.IsVisible = false;
        if (vm.SelectedActiveAppGroup != destination)
            vm.SelectedActiveAppGroup = destination;
        return true;
    }

    private async void OnBrowseExeClicked(object? sender, RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel?.StorageProvider == null) return;
        var revision = ++_pickerRevision;
        AppPickerError.IsVisible = false;
        try
        {
            var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = Strings.SelectExecutableDialogTitle,
                AllowMultiple = false,
                FileTypeFilter = OperatingSystem.IsWindows()
                    ? [new FilePickerFileType(Strings.ExecutableFileFilter) { Patterns = ["*.exe"] }, FilePickerFileTypes.All]
                    : [FilePickerFileTypes.All]
            });
            if (files.Count == 0 || !CanEdit(revision)) return;
            var name = Path.GetFileName(files[0].TryGetLocalPath() ?? files[0].Path.LocalPath);
            if (!string.IsNullOrWhiteSpace(name)) TryAddProcess(name);
        }
        catch (OperationCanceledException) { }
        catch
        {
            if (!CanEdit(revision)) return;
            AppPickerError.Text = Strings.AppPickFailure;
            AppPickerError.IsVisible = true;
        }
    }

    private static Task<List<string>> ReadProcessNamesAsync() =>
        Task.Run(() =>
        {
            return Process.GetProcesses()
                .Select(p =>
                {
                    try
                    {
                        var rawName = p.ProcessName;
                        if (string.IsNullOrWhiteSpace(rawName) || ExcludedSystemProcesses.Contains(rawName))
                            return null;

                        var name = rawName;
                        if (OperatingSystem.IsWindows() && !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                            name += ".exe";

                        return name;
                    }
                    catch
                    {
                        return null;
                    }
                    finally
                    {
                        p.Dispose();
                    }
                })
                .OfType<string>()
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ToList();
        });

    private async void OnProcessPickerOpened(object? sender, EventArgs e)
    {
        var revision = _processRevision = ++_pickerRevision;
        _processes = null;
        ProcessMatches.ItemsSource = null;
        ProcessMatches.IsVisible = false;
        ProcessPickerStatus.IsVisible = true;
        ProcessPickerStatus.Text = Strings.LoadingProcesses;
        ProcessScope.Text = Strings.AppProcessScope;
        AddProcess.Content = Strings.BtnAdd;
        ProcessQuery.PlaceholderText = Strings.AppProcessSearch;
        Avalonia.Automation.AutomationProperties.SetName(ProcessQuery, Strings.AppProcessSearch);
        ProcessQuery.Text = string.Empty;
        ProcessQuery.Focus();
        try
        {
            var names = await QueryRunningProcesses();
            if (!CanEdit(revision)) return;
            _processes = names;
            FilterProcesses();
        }
        catch
        {
            if (CanEdit(revision)) ProcessPickerStatus.Text = Strings.AppPickFailure;
        }
    }

    private void OnProcessPickerClosed(object? sender, EventArgs e)
    {
        _pickerRevision++;
        _processes = null;
        ProcessMatches.ItemsSource = null;
        ProcessQuery.Text = string.Empty;
    }

    private void OnProcessQueryChanged(object? sender, TextChangedEventArgs e) => FilterProcesses();

    private void FilterProcesses()
    {
        if (_processes == null) return;
        var query = ProcessQuery.Text?.Trim() ?? string.Empty;
        var matches = _processes.Where(name => name.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();
        ProcessMatches.ItemsSource = matches;
        ProcessMatches.SelectedIndex = matches.Count == 1 ? 0 : -1;
        ProcessMatches.IsVisible = matches.Count != 0;
        ProcessPickerStatus.IsVisible = matches.Count == 0;
        ProcessPickerStatus.Text = _processes.Count == 0 ? Strings.NoRunningProcessesFound : Strings.AppProcessNoMatch;
    }

    private void OnProcessPickerKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Down && ProcessQuery.IsFocused && ProcessMatches.IsVisible)
        {
            ProcessMatches.SelectedIndex = 0;
            ProcessMatches.Focus();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && ProcessMatches.SelectedItem != null)
        {
            e.Handled = true;
            CommitProcess();
        }
    }

    private void AddSelectedProcess(object? sender, RoutedEventArgs e) => CommitProcess();

    private void ProcessDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (e.Source is Control source && source.FindAncestorOfType<ListBoxItem>(includeSelf: true) is { } item &&
            item.DataContext == ProcessMatches.SelectedItem) CommitProcess();
    }

    private void CommitProcess()
    {
        if (_processes == null || !CanEdit(_processRevision) || ProcessMatches.SelectedItem is not string name ||
            !name.Contains(ProcessQuery.Text?.Trim() ?? string.Empty, StringComparison.OrdinalIgnoreCase)) return;
        RunningProcessesButton.Flyout?.Hide();
        TryAddProcess(name);
    }
}
