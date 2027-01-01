using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VPNRouter.App.Localization;

namespace VPNRouter.App.ViewModels;

public partial class AppGroupViewModel : ViewModelBase
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayName))]
    private string _name = string.Empty;

    [ObservableProperty] private string _description = string.Empty;
    [ObservableProperty] private bool _isChecked;
    [ObservableProperty] private bool _isExpanded;
    [ObservableProperty] private bool _isCustomGroup;
    [ObservableProperty] private bool _isCustomCategory;

    public ObservableCollection<AppItemViewModel> Apps { get; } = new();

    public string DisplayName => Strings.GroupDisplayName(Name);

    public string SelectionCount => $"{Apps.Count(a => a.IsChecked)}/{Apps.Count}";
    public string SelectionLabel => $"{Strings.AppSelectionCount} {SelectionCount}";
    public bool CanSelectAll => Apps.Any(item => !item.IsChecked);
    public bool CanClearAll => Apps.Any(item => item.IsChecked);

    private readonly HashSet<AppItemViewModel> _tracked = [];

    public AppGroupViewModel() => Apps.CollectionChanged += OnMembershipChanged;

    private void OnMembershipChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
            foreach (var item in _tracked) item.PropertyChanged -= OnItemChanged;
            _tracked.Clear();
        }
        if (e.OldItems != null)
            foreach (AppItemViewModel item in e.OldItems)
                if (!Apps.Contains(item) && _tracked.Remove(item)) item.PropertyChanged -= OnItemChanged;
        if (e.NewItems != null)
            foreach (AppItemViewModel item in e.NewItems)
                if (_tracked.Add(item)) item.PropertyChanged += OnItemChanged;
        NotifySelectionChanged();
    }

    private void OnItemChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is null or "" or nameof(AppItemViewModel.IsChecked)) NotifySelectionChanged();
    }

    private void NotifySelectionChanged()
    {
        OnPropertyChanged(nameof(SelectionCount));
        OnPropertyChanged(nameof(SelectionLabel));
        OnPropertyChanged(nameof(CanSelectAll));
        OnPropertyChanged(nameof(CanClearAll));
    }

    public AppGroupViewModel(string name, string description, bool isChecked = false) : this()
    {
        Name = name;
        Description = description;
        IsChecked = isChecked;
    }

    public System.Func<System.IDisposable>? BeginBatchUpdate { get; set; }

    partial void OnIsCheckedChanged(bool value)
    {
        using var _ = BeginBatchUpdate?.Invoke();
        foreach (var app in Apps)
            app.IsChecked = value;
    }

    [RelayCommand]
    private void SelectAll()
    {
        IsChecked = true;
        using var _ = BeginBatchUpdate?.Invoke();
        foreach (var app in Apps) app.IsChecked = true;
    }

    [RelayCommand]
    private void ClearAll()
    {
        IsChecked = false;
        using var _ = BeginBatchUpdate?.Invoke();
        foreach (var app in Apps) app.IsChecked = false;
    }

    public void NotifyDisplayNameChanged()
    {
        OnPropertyChanged(nameof(DisplayName));
        OnPropertyChanged(nameof(SelectionLabel));
    }

    public override string ToString()
    {
        return Apps.Count > 0 ? $"{DisplayName} ({Apps.Count})" : DisplayName;
    }
}
