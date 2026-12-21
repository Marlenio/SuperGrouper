using System.Collections.Generic;
using System.IO;
using SuperGrouper.Models;
using SuperGrouper.Services;

namespace SuperGrouper.ViewModels;

/// <summary>
/// Pane associated with a real directory (local, network, UNC, cloud).
/// Shows the actual content of the directory, updated automatically
/// (FileSystemWatcher + periodic fallback refresh + manual).
/// Operations on real files (copy/move) are explicit and
/// confirmed by the user; deleting a pane does not touch the directory.
/// </summary>
public sealed class DirectoryPaneViewModel : PaneViewModelBase
{
    private readonly List<string> _backStack = new();
    private readonly List<string> _forwardStack = new();
    private DirectoryMonitorService? _monitor;
    private string _currentPath = "";
    private bool _isLoading;
    private int _loadGeneration;

    public DirectoryPaneViewModel(MainViewModel owner, PaneConfig config) : base(owner, config)
    {
        InitCommands();
        OpenInExplorerCommand = new RelayCommand(_ => OpenCurrentInExplorer(), _ => CanOpenInExplorer);
        NavigateBackCommand = new RelayCommand(_ => NavigateBack(), _ => CanNavigateBack);
        NavigateForwardCommand = new RelayCommand(_ => NavigateForward(), _ => CanNavigateForward);
        NavigateUpCommand = new RelayCommand(_ => NavigateUp(), _ => CanNavigateUp);
        CopyItemCommand = new RelayCommand(p => CopyOrMoveItem(p as PaneItemViewModel, copy: true), p => p is PaneItemViewModel);
        MoveItemRealCommand = new RelayCommand(p => CopyOrMoveItem(p as PaneItemViewModel, copy: false), p => p is PaneItemViewModel);
        SetDirectoryCommand = new RelayCommand(_ => Owner.RequestSetDirectory(this));

        _currentPath = config.DirectoryPath ?? "";
        if (!string.IsNullOrEmpty(_currentPath))
        {
            StartMonitor();
            LoadDirectory(_currentPath, recordHistory: false);
        }
    }

    // ---- Navigation ----

    public string CurrentPath => _currentPath;

    public bool CanNavigateBack => _backStack.Count > 0;
    public bool CanNavigateForward => _forwardStack.Count > 0;

    public bool CanNavigateUp
    {
        get
        {
            if (string.IsNullOrEmpty(_currentPath)) return false;
            try
            {
                var parent = Directory.GetParent(_currentPath);
                return parent != null;
            }
            catch { return false; }
        }
    }

    public bool CanOpenInExplorer => Directory.Exists(_currentPath);

    public RelayCommand OpenInExplorerCommand { get; }
    public RelayCommand NavigateBackCommand { get; }
    public RelayCommand NavigateForwardCommand { get; }
    public RelayCommand NavigateUpCommand { get; }
    public RelayCommand CopyItemCommand { get; }
    public RelayCommand MoveItemRealCommand { get; }
    public RelayCommand SetDirectoryCommand { get; }

    public void NavigateTo(string path, bool recordHistory = true)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path)) return;
        if (recordHistory && !string.IsNullOrEmpty(_currentPath) &&
            !path.Equals(_currentPath, StringComparison.OrdinalIgnoreCase))
        {
            _backStack.Add(_currentPath);
            _forwardStack.Clear();
        }
        Config.DirectoryPath = path;
        _currentPath = path;
        OnPropertyChanged(nameof(EmptyMessageText));
        StartMonitor();
        LoadDirectory(path, recordHistory: false);
        RaiseConfigChanged();
        RaiseNavigationChanged();
    }

    public void NavigateBack()
    {
        if (_backStack.Count == 0) return;
        _forwardStack.Add(_currentPath);
        var path = _backStack[^1];
        _backStack.RemoveAt(_backStack.Count - 1);
        Config.DirectoryPath = path;
        _currentPath = path;
        OnPropertyChanged(nameof(EmptyMessageText));
        StartMonitor();
        LoadDirectory(path, recordHistory: false);
        RaiseConfigChanged();
        RaiseNavigationChanged();
    }

    public void NavigateForward()
    {
        if (_forwardStack.Count == 0) return;
        _backStack.Add(_currentPath);
        var path = _forwardStack[^1];
        _forwardStack.RemoveAt(_forwardStack.Count - 1);
        Config.DirectoryPath = path;
        _currentPath = path;
        OnPropertyChanged(nameof(EmptyMessageText));
        StartMonitor();
        LoadDirectory(path, recordHistory: false);
        RaiseConfigChanged();
        RaiseNavigationChanged();
    }

    public void NavigateUp()
    {
        try
        {
            var parent = Directory.GetParent(_currentPath);
            if (parent != null) NavigateTo(parent.FullName);
        }
        catch (Exception ex)
        {
            App.Log?.Warn("NavigateUp fallito: " + ex.Message);
        }
    }

    public void OpenCurrentInExplorer()
    {
        try
        {
            if (Directory.Exists(_currentPath))
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(_currentPath) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            App.Log?.Error("Apertura in Explorer fallita", ex);
        }
    }

    public event Action? NavigationChanged;
    private void RaiseNavigationChanged() => NavigationChanged?.Invoke();

    // ---- Directory monitoring ----

    private void StartMonitor()
    {
        _monitor?.Dispose();
        _monitor = null;
        if (string.IsNullOrEmpty(_currentPath)) return;

        try
        {
            _monitor = new DirectoryMonitorService(
                _currentPath,
                Owner.Settings.DirectoryRefreshSeconds,
                () => LoadDirectory(_currentPath, recordHistory: false));
        }
        catch (Exception ex)
        {
            App.Log?.Warn("Avvio monitoraggio directory fallito: " + ex.Message);
        }
    }

    /// <summary>Updates the monitoring interval (from the settings).</summary>
    public void UpdateRefreshInterval(int seconds) => _monitor?.SetRefreshInterval(seconds);

    public override void RefreshContent()
    {
        _monitor?.RefreshNow();
        if (string.IsNullOrEmpty(_currentPath)) { Items.Clear(); ItemsView.Clear(); return; }
        LoadDirectory(_currentPath, recordHistory: false);
    }

    /// <summary>
    /// Loads the directory content on a background thread:
    /// the UI never freezes, even with unreachable network directories
    /// or with thousands of items.
    /// </summary>
    private void LoadDirectory(string path, bool recordHistory)
    {
        // Ogni richiesta incrementa la generazione: se un caricamento è in
        // corso, la nuova richiesta (es. navigazione) non viene persa ma viene
        // rilanciata al completamento di quella in corso.
        int generation = ++_loadGeneration;
        if (_isLoading) return;
        _isLoading = true;

        string capturedPath = path;
        Task.Run(() =>
        {
            List<PaneItemViewModel> loaded = new();
            bool available = false;
            try
            {
                if (!Directory.Exists(capturedPath))
                {
                    // It may have become available again: retry once
                    available = false;
                }
                else
                {
                    available = true;
                    foreach (var entry in Directory.EnumerateFileSystemEntries(capturedPath))
                    {
                        try
                        {
                            bool isDir = Directory.Exists(entry);
                            var item = new PaneItemViewModel
                            {
                                Path = entry,
                                IsDirectory = isDir,
                                ManualOrder = loaded.Count
                            };
                            if (!isDir)
                            {
                                var fi = new FileInfo(entry);
                                item.Size = fi.Length;
                                item.Modified = fi.LastWriteTime;
                            }
                            else
                            {
                                item.Modified = Directory.GetLastWriteTime(entry);
                            }
                            loaded.Add(item);
                        }
                        catch
                        {
                            // Single item not readable: skip it, don't block everything
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                // Unreachable network directory, access denied, etc.
                App.Log?.Warn($"Lettura di {capturedPath} fallita: {ex.Message}");
                available = false;
            }

            Owner.Dispatcher.BeginInvoke(() =>
            {
                _isLoading = false;
                if (generation != _loadGeneration)
                {
                    // Nel frattempo è arrivata una richiesta più recente
                    // (es. l'utente ha navigato altrove): si riparte con il
                    // percorso corrente, così la navigazione non va persa.
                    LoadDirectory(_currentPath, recordHistory: false);
                    return;
                }

                IsDirectoryAvailable = available;

                Items.Clear();
                foreach (var item in loaded) Items.Add(item);

                // Load the icons asynchronously (from the cache)
                foreach (var item in Items)
                    _ = item.LoadIconAsync(Owner.IconCache, IconSize);

                RefreshView();
            });
        });
    }

    private bool _isDirectoryAvailable = true;
    /// <summary>false if the directory is temporarily unreachable.</summary>
    public bool IsDirectoryAvailable
    {
        get => _isDirectoryAvailable;
        set { if (SetProperty(ref _isDirectoryAvailable, value)) OnPropertyChanged(nameof(ShowUnavailableMessage)); }
    }

    public override bool ShowUnavailableMessage => !IsDirectoryAvailable && !string.IsNullOrEmpty(_currentPath);

    /// <summary>Without an associated directory the generic "no items"
    /// message would invite dragging; explain instead how to set one.</summary>
    public override string EmptyMessageText =>
        string.IsNullOrEmpty(_currentPath)
            ? L("Pane_NoDirectory")
            : base.EmptyMessageText;

    // ---- Operations on real files (copy/move) ----

    /// <summary>
    /// Copies or moves an item into the current directory.
    /// EXPLICIT operation on real files: asks the user for confirmation.
    /// </summary>
    private async void CopyOrMoveItem(PaneItemViewModel? item, bool copy)
    {
        if (item == null || string.IsNullOrEmpty(_currentPath) || !Directory.Exists(_currentPath)) return;

        string source = item.Path;
        string dest = System.IO.Path.Combine(_currentPath, item.Name);

        // Don't touch files that already exist
        if (File.Exists(dest) || Directory.Exists(dest))
        {
            Owner.ShowInfo(LocalizationService.Instance.Get("Pane_NameAlreadyExists"));
            return;
        }

        string actionKey = copy ? "Pane_Copy" : "Pane_Move";
        string message = string.Format(
            LocalizationService.Instance.Get("Pane_CopyMoveMessage"),
            LocalizationService.Instance.Get(actionKey), item.Name);

        if (!Owner.Confirm(LocalizationService.Instance.Get("Pane_CopyMoveTitle"), message))
            return;

        try
        {
            // Copy/move on a background thread: a large file or folder must
            // not freeze the interface.
            await Task.Run(() => PerformCopyOrMove(source, dest, item.IsDirectory, copy));
            App.Log?.Info($"{(copy ? "Copia" : "Spostamento")} di {source} in {dest} eseguita su conferma utente.");
            LoadDirectory(_currentPath, recordHistory: false);
        }
        catch (Exception ex)
        {
            App.Log?.Error("Operazione su file reale fallita", ex);
            Owner.ShowError(ex.Message);
        }
    }

    /// <summary>Performs the real copy/move (called on a background thread).
    /// If a folder copy fails halfway, the partial copy is removed.</summary>
    private static void PerformCopyOrMove(string source, string dest, bool isDirectory, bool copy)
    {
        if (copy)
        {
            if (isDirectory)
            {
                try
                {
                    CopyDirectoryRecursive(source, dest);
                }
                catch
                {
                    try { if (Directory.Exists(dest)) Directory.Delete(dest, recursive: true); } catch { }
                    throw;
                }
            }
            else
            {
                File.Copy(source, dest);
            }
        }
        else
        {
            if (isDirectory) Directory.Move(source, dest);
            else File.Move(source, dest);
        }
    }

    /// <summary>Moves a directory item to the Recycle Bin (recoverable):
    /// in 0.1.0 there is no permanent file deletion at all.</summary>
    public void DeleteItemToRecycleBin(PaneItemViewModel item)
    {
        string path = item.Path;
        try
        {
            if (Directory.Exists(path))
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(path,
                    Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                    Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
            else if (File.Exists(path))
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(path,
                    Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                    Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
            else
                return; // already not present: nothing to do
            App.Log?.Info($"Elemento {path} spostato nel Cestino su conferma utente.");
            LoadDirectory(_currentPath, recordHistory: false);
        }
        catch (Exception ex)
        {
            App.Log?.Error("Spostamento nel Cestino fallito", ex);
            Owner.ShowError(string.Format(LocalizationService.Instance.Get("Item_DeleteError"), item.Name));
        }
    }

    private static void CopyDirectoryRecursive(string source, string dest)
    {
        Directory.CreateDirectory(dest);
        foreach (var file in Directory.GetFiles(source))
            File.Copy(file, System.IO.Path.Combine(dest, System.IO.Path.GetFileName(file)));
        foreach (var dir in Directory.GetDirectories(source))
            CopyDirectoryRecursive(dir, System.IO.Path.Combine(dest, System.IO.Path.GetFileName(dir)));
    }

    public void Dispose()
    {
        _monitor?.Dispose();
        _monitor = null;
    }

    /// <summary>
    /// Handles files/folders dropped from Explorer onto the pane:
    /// the operation on real files (copy or move) is explicit
    /// and requires confirmation (Yes = copy, No = move, Cancel = exit).
    /// </summary>
    public async void AddDroppedFiles(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0) return;

        // The pane doesn't have an associated directory yet: ask to set one
        // and, if the user confirms, retry the drop with the same files.
        if (string.IsNullOrEmpty(_currentPath))
        {
            var ask = System.Windows.MessageBox.Show(
                LocalizationService.Instance.Get("Pane_NoDirectoryAsk"),
                LocalizationService.Instance.Get("Pane_DropTitle"),
                System.Windows.MessageBoxButton.YesNo,
                System.Windows.MessageBoxImage.Question);
            if (ask != System.Windows.MessageBoxResult.Yes) return;
            Owner.RequestSetDirectory(this);
            if (string.IsNullOrEmpty(_currentPath) || !Directory.Exists(_currentPath)) return;
            AddDroppedFiles(paths); // retry now that the directory has been set
            return;
        }

        // The stored directory no longer exists (moved/removed): warn.
        if (!Directory.Exists(_currentPath))
        {
            System.Windows.MessageBox.Show(
                string.Format(
                    LocalizationService.Instance.Get("Pane_DirectoryMissing"),
                    _currentPath),
                LocalizationService.Instance.Get("Pane_DropTitle"),
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Warning);
            return;
        }

        string message = string.Format(
            LocalizationService.Instance.Get("Pane_DropMessage"),
            paths.Count, _currentPath);

        var result = System.Windows.MessageBox.Show(
            message,
            LocalizationService.Instance.Get("Pane_DropTitle"),
            System.Windows.MessageBoxButton.YesNoCancel,
            System.Windows.MessageBoxImage.Question);

        if (result == System.Windows.MessageBoxResult.Cancel) return;
        bool copy = result == System.Windows.MessageBoxResult.Yes;

        int done = 0;
        string target = _currentPath;
        try
        {
            // File operations on a background thread: large files or folders
            // must not freeze the interface.
            await Task.Run(() =>
            {
                foreach (var source in paths)
                {
                    try
                    {
                        string name = System.IO.Path.GetFileName(source.TrimEnd(System.IO.Path.DirectorySeparatorChar));
                        if (string.IsNullOrEmpty(name)) continue;
                        string dest = System.IO.Path.Combine(target, name);
                        if (File.Exists(dest) || Directory.Exists(dest)) continue; // don't touch existing files

                        PerformCopyOrMove(source, dest, Directory.Exists(source), copy);
                        done++;
                    }
                    catch (Exception ex)
                    {
                        App.Log?.Warn($"Rilascio di {source} fallito: {ex.Message}");
                    }
                }
            });
        }
        finally
        {
            App.Log?.Info($"Rilascio completato: {done}/{paths.Count} elementi ({(copy ? "copia" : "spostamento")}) in {target}.");
            LoadDirectory(_currentPath, recordHistory: false);
        }
    }
}