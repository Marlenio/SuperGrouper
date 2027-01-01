using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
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
    private readonly CancellationTokenSource _disposeCts = new();
    private DirectoryMonitorService? _monitor;
    private string _currentPath = "";
    private bool _isLoading;
    private int _loadGeneration;
    private bool _disposed;

    public DirectoryPaneViewModel(MainViewModel owner, PaneConfig config) : base(owner, config)
    {
        InitCommands();
        OpenInExplorerCommand = new RelayCommand(_ => OpenCurrentInExplorer(), _ => CanOpenInExplorer);
        NavigateBackCommand = new RelayCommand(_ => NavigateBack(), _ => CanNavigateBack);
        NavigateForwardCommand = new RelayCommand(_ => NavigateForward(), _ => CanNavigateForward);
        NavigateUpCommand = new RelayCommand(_ => NavigateUp(), _ => CanNavigateUp);
        CopyItemCommand = new RelayCommand(p => { _ = CopyOrMoveItemAsync(p as PaneItemViewModel, copy: true); }, p => p is PaneItemViewModel);
        MoveItemRealCommand = new RelayCommand(p => { _ = CopyOrMoveItemAsync(p as PaneItemViewModel, copy: false); }, p => p is PaneItemViewModel);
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
                // Path.GetDirectoryName is a string operation and does not
                // access the network, unlike Directory.GetParent.
                return !string.IsNullOrEmpty(Path.GetDirectoryName(_currentPath));
            }
            catch { return false; }
        }
    }

    public bool CanOpenInExplorer => !string.IsNullOrEmpty(_currentPath) && _isDirectoryAvailable;

    public RelayCommand OpenInExplorerCommand { get; }
    public RelayCommand NavigateBackCommand { get; }
    public RelayCommand NavigateForwardCommand { get; }
    public RelayCommand NavigateUpCommand { get; }
    public RelayCommand CopyItemCommand { get; }
    public RelayCommand MoveItemRealCommand { get; }
    public RelayCommand SetDirectoryCommand { get; }

    public void NavigateTo(string path, bool recordHistory = true)
    {
        if (_disposed || string.IsNullOrWhiteSpace(path)) return;
        if (recordHistory && !string.IsNullOrEmpty(_currentPath) &&
            !path.Equals(_currentPath, StringComparison.OrdinalIgnoreCase))
        {
            _backStack.Add(_currentPath);
            _forwardStack.Clear();
        }
        Config.DirectoryPath = path;
        _currentPath = path;
        OnPropertyChanged(nameof(EmptyMessageText));
        OnPropertyChanged(nameof(CanOpenInExplorer));
        OnPropertyChanged(nameof(CanNavigateUp));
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
            var parent = Path.GetDirectoryName(_currentPath);
            if (!string.IsNullOrEmpty(parent)) NavigateTo(parent);
        }
        catch (Exception ex)
        {
            App.Log?.Warn("NavigateUp failed: " + ex.Message);
        }
    }

    public void OpenCurrentInExplorer()
    {
        try
        {
            if (!string.IsNullOrEmpty(_currentPath))
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(_currentPath) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            App.Log?.Error("Open in Explorer failed", ex);
        }
    }

    public event Action? NavigationChanged;
    private void RaiseNavigationChanged() => NavigationChanged?.Invoke();

    // ---- Directory monitoring ----

    private void StartMonitor()
    {
        if (_disposed) return;
        _monitor?.Dispose();
        _monitor = null;
        if (string.IsNullOrEmpty(_currentPath)) return;

        try
        {
            _monitor = new DirectoryMonitorService(
                _currentPath,
                Owner.Settings.DirectoryRefreshSeconds,
                () => LoadDirectory(_currentPath, recordHistory: false),
                Owner.Dispatcher);
        }
        catch (Exception ex)
        {
            App.Log?.Warn("Directory monitoring start failed: " + ex.Message);
        }
    }

    /// <summary>Updates the monitoring interval (from the settings).</summary>
    public void UpdateRefreshInterval(int seconds) => _monitor?.SetRefreshInterval(seconds);

    public override void RefreshContent()
    {
        // LoadDirectory is the single refresh path. Calling both the monitor
        // and LoadDirectory here would start two concurrent loads.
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
        if (_disposed || string.IsNullOrEmpty(path)) return;

        // Every request bumps the generation counter: if a load is running,
        // the new request (e.g. navigation) is not lost but is re-launched
        // when the running one completes.
        int generation = ++_loadGeneration;
        if (_isLoading) return;
        _isLoading = true;

        string capturedPath = path;
        Task.Run(() =>
        {
            List<PaneItemViewModel> loaded = new();
            bool available = false;
            bool truncated = false;
            try
            {
                if (Directory.Exists(capturedPath))
                {
                    available = true;
                    foreach (var entry in Directory.EnumerateFileSystemEntries(capturedPath))
                    {
                        // A huge directory must not pin the worker forever, and a
                        // closed pane must stop reading immediately.
                        if (_disposeCts.IsCancellationRequested) return;
                        if (loaded.Count >= MaxDirectoryEntries) { truncated = true; break; }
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
                    if (truncated)
                        App.Log?.Warn($"Directory {capturedPath} lists more than {MaxDirectoryEntries} entries: the pane shows only the first {MaxDirectoryEntries}.");
                }
            }
            catch (Exception ex)
            {
                // Unreachable network directory, access denied, etc.
                App.Log?.Warn($"Reading {capturedPath} failed: {ex.Message}");
                available = false;
            }

            Owner.Dispatcher.BeginInvoke(() =>
            {
                if (_disposed) return;
                _isLoading = false;
                if (generation != _loadGeneration)
                {
                    // A newer request arrived in the meantime (e.g. the user
                    // navigated elsewhere): restart with the current path,
                    // so the navigation is not lost.
                    LoadDirectory(_currentPath, recordHistory: false);
                    return;
                }

                IsDirectoryAvailable = available;
                OnPropertyChanged(nameof(CanOpenInExplorer));
                IsTruncated = truncated;

                // The periodic refresh fires even when nothing changed: rebuilding
                // the whole item list (and re-requesting every icon) on a directory
                // with thousands of entries is the most visible cost of a tick.
                string signature = SignatureOf(loaded);
                if (signature == _lastSignature && Items.Count > 0)
                {
                    RefreshView();
                    return;
                }
                _lastSignature = signature;

                Items.Clear();
                foreach (var item in loaded) Items.Add(item);

                // Load the icons asynchronously (from the cache)
                foreach (var item in Items)
                    _ = item.LoadIconAsync(Owner.IconCache, IconSize, _disposeCts.Token);

                RefreshView();
            });
        }, _disposeCts.Token);
    }

    /// <summary>Upper bound of the entries a directory pane lists: protects the UI
    /// and the icon cache on enormous directories.</summary>
    internal const int MaxDirectoryEntries = 10000;

    private string _lastSignature = string.Empty;

    private static string SignatureOf(List<PaneItemViewModel> items)
    {
        var sb = new System.Text.StringBuilder(items.Count * 24);
        foreach (var i in items)
            sb.Append(i.Path).Append('|').Append(i.Modified.Ticks).Append(';');
        return sb.ToString();
    }

    private bool _isTruncated;
    /// <summary>true when the directory holds more entries than the pane lists.</summary>
    public bool IsTruncated
    {
        get => _isTruncated;
        set { if (SetProperty(ref _isTruncated, value)) OnPropertyChanged(nameof(ShowTruncatedNotice)); }
    }

    public bool ShowTruncatedNotice => IsTruncated && IsDirectoryAvailable;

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
    private async Task CopyOrMoveItemAsync(PaneItemViewModel? item, bool copy)
    {
        if (item == null || _disposed || string.IsNullOrEmpty(_currentPath)) return;

        string source = item.Path;
        string name;
        try { name = Path.GetFileName(source.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)); }
        catch { name = item.Name; }
        if (string.IsNullOrEmpty(name)) return;
        string dest = Path.Combine(_currentPath, name);

        bool destinationExists = await Task.Run(
            () => File.Exists(dest) || Directory.Exists(dest), _disposeCts.Token);
        if (destinationExists)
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
            // not freeze the interface. The operation is cancellable on dispose.
            await Task.Run(() => PerformCopyOrMove(source, dest, item.IsDirectory, copy, _disposeCts.Token), _disposeCts.Token);
            if (_disposed) return;
            App.Log?.Info($"{(copy ? "Copy" : "Move")} of {source} to {dest} performed upon user confirmation.");
            LoadDirectory(_currentPath, recordHistory: false);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            App.Log?.Error("Real-file operation failed", ex);
            if (!_disposed) Owner.ShowError(ex.Message);
        }
    }

    /// <summary>Performs the real copy/move (called on a background thread).
    /// Copies use a unique temporary destination and are moved into place only
    /// after success; cleanup is limited to that temporary destination.</summary>
    internal static void PerformCopyOrMove(string source, string dest, bool isDirectory, bool copy, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        string fullSource = Path.GetFullPath(source);
        string fullDest = Path.GetFullPath(dest);
        if (fullSource.Equals(fullDest, StringComparison.OrdinalIgnoreCase))
            throw new IOException("Source and destination are the same path.");
        if (isDirectory && IsSubPath(fullSource, fullDest))
            throw new IOException("A directory cannot be copied or moved inside itself.");
        if (File.Exists(dest) || Directory.Exists(dest))
            throw new IOException("The destination already exists.");

        if (!copy)
        {
            if (isDirectory) Directory.Move(source, dest);
            else File.Move(source, dest);
            return;
        }

        string temp = dest + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            if (isDirectory)
            {
                CopyDirectoryRecursive(source, temp, token);
                Directory.Move(temp, dest);
            }
            else
            {
                File.Copy(source, temp, overwrite: false);
                File.Move(temp, dest);
            }
        }
        catch
        {
            // Only the unique temporary path created by this operation is removed.
            try
            {
                if (Directory.Exists(temp)) Directory.Delete(temp, recursive: true);
                else if (File.Exists(temp)) File.Delete(temp);
            }
            catch { }
            throw;
        }
    }

    internal static bool IsSubPath(string parent, string candidate)
    {
        string parentWithSeparator = parent.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        return candidate.StartsWith(parentWithSeparator, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The shell only honors the "undo" request on volumes that own a
    /// Recycle Bin: network shares, UNC paths and some cloud/removable locations
    /// are deleted permanently. Since this application never performs a
    /// permanent deletion, those locations are refused instead of attempted.</summary>
    internal static bool RecycleBinSupported(string path)
    {
        try
        {
            if (path.StartsWith(@"\\", StringComparison.Ordinal)) return false; // UNC
            string? root = Path.GetPathRoot(path);
            if (string.IsNullOrWhiteSpace(root)) return false;
            return new DriveInfo(root).DriveType != DriveType.Network;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Moves a directory item to the Recycle Bin (recoverable):
    /// the application never performs a permanent file deletion.</summary>
    public async Task DeleteItemToRecycleBin(PaneItemViewModel item)
    {
        string path = item.Path;
        try
        {
            bool exists = await Task.Run(
                () => Directory.Exists(path) || File.Exists(path), _disposeCts.Token);
            if (!exists) return;

            if (!RecycleBinSupported(path))
            {
                App.Log?.Warn($"Refusing to delete {path}: the location has no Recycle Bin.");
                if (!_disposed)
                    Owner.ShowError(string.Format(LocalizationService.Instance.Get("Item_DeleteNoRecycleBin"), item.Name));
                return;
            }

            await Task.Run(() =>
            {
                if (Directory.Exists(path))
                    Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(path,
                        Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                        Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                else if (File.Exists(path))
                    Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(path,
                        Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                        Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
            }, _disposeCts.Token);
            if (_disposed) return;
            App.Log?.Info($"Item {path} moved to the Recycle Bin upon user confirmation.");
            LoadDirectory(_currentPath, recordHistory: false);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            App.Log?.Error("Move to Recycle Bin failed", ex);
            if (!_disposed)
                Owner.ShowError(string.Format(LocalizationService.Instance.Get("Item_DeleteError"), item.Name));
        }
    }

    /// <summary>Maximum directory nesting copied (protection against runaway trees).</summary>
    internal const int MaxCopyDepth = 64;

    internal static void CopyDirectoryRecursive(string source, string dest, CancellationToken token = default, int depth = 0)
    {
        token.ThrowIfCancellationRequested();
        if (depth > MaxCopyDepth)
            throw new IOException($"Directory nesting deeper than {MaxCopyDepth} is not copied: " + source);

        var sourceInfo = new DirectoryInfo(source);
        if ((sourceInfo.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Reparse points/junctions are not followed during copy: " + source);

        Directory.CreateDirectory(dest);
        foreach (var file in Directory.GetFiles(source))
        {
            token.ThrowIfCancellationRequested();
            // Links are treated like directories: copying them would follow the
            // target and duplicate content the user never selected.
            if ((new FileInfo(file).Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Reparse points/junctions are not followed during copy: " + file);
            File.Copy(file, Path.Combine(dest, Path.GetFileName(file)), overwrite: false);
        }
        foreach (var dir in Directory.GetDirectories(source))
        {
            token.ThrowIfCancellationRequested();
            var dirInfo = new DirectoryInfo(dir);
            if ((dirInfo.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Reparse points/junctions are not followed during copy: " + dir);
            CopyDirectoryRecursive(dir, Path.Combine(dest, Path.GetFileName(dir)), token, depth + 1);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ++_loadGeneration;
        _disposeCts.Cancel();
        _monitor?.Dispose();
        _monitor = null;
        _disposeCts.Dispose();
    }

    /// <summary>
    /// Handles files/folders dropped from Explorer onto the pane:
    /// the operation on real files (copy or move) is explicit
    /// and requires confirmation (Yes = copy, No = move, Cancel = exit).
    /// </summary>
    public async Task AddDroppedFiles(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0 || _disposed) return;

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
            if (string.IsNullOrEmpty(_currentPath) || _disposed) return;
            _ = AddDroppedFiles(paths); // retry now that the directory has been set
            return;
        }

        // The stored directory no longer exists (moved/removed): warn without
        // blocking the UI thread on a network path.
        bool targetExists = await Task.Run(() => Directory.Exists(_currentPath), _disposeCts.Token);
        if (!targetExists)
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

        string target = _currentPath;
        try
        {
            int[] counts = await Task.Run(() =>
            {
                int count = 0, skipped = 0, failed = 0;
                foreach (var source in paths)
                {
                    try
                    {
                        string name = Path.GetFileName(source.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                        if (string.IsNullOrEmpty(name)) { failed++; continue; }
                        string dest = Path.Combine(target, name);
                        // Existing files are never touched: they are counted and
                        // reported, otherwise the drop looks like it did nothing.
                        if (File.Exists(dest) || Directory.Exists(dest)) { skipped++; continue; }

                        PerformCopyOrMove(source, dest, Directory.Exists(source), copy, _disposeCts.Token);
                        count++;
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex)
                    {
                        failed++;
                        App.Log?.Warn($"Drop of {source} failed: {ex.Message}");
                    }
                }
                return new[] { count, skipped, failed };
            }, _disposeCts.Token);

            if (!_disposed)
            {
                App.Log?.Info($"Drop completed: {counts[0]}/{paths.Count} items ({(copy ? "copy" : "move")}) in {target}.");
                if (counts[1] > 0 || counts[2] > 0)
                    Owner.ShowInfo(string.Format(
                        LocalizationService.Instance.Get("Pane_DropSummary"),
                        counts[0], counts[1], counts[2]));
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            App.Log?.Error("Drop operation failed", ex);
            if (!_disposed) Owner.ShowError(ex.Message);
        }
        finally
        {
            if (!_disposed) LoadDirectory(_currentPath, recordHistory: false);
        }
    }
}
