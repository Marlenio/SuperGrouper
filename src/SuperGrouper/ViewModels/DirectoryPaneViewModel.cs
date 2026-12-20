using System.Collections.Generic;
using System.IO;
using SuperGrouper.Models;
using SuperGrouper.Services;

namespace SuperGrouper.ViewModels;

/// <summary>
/// Riquadro associato a una directory reale (locale, rete, UNC, cloud).
/// Mostra il contenuto effettivo della directory, aggiornato automaticamente
/// (FileSystemWatcher + aggiornamento periodico di riserva + manuale).
/// Le operazioni sui file reali (copia/spostamento) sono esplicite e
/// confermate dall'utente; l'eliminazione di un riquadro non tocca la directory.
/// </summary>
public sealed class DirectoryPaneViewModel : PaneViewModelBase
{
    private readonly List<string> _backStack = new();
    private readonly List<string> _forwardStack = new();
    private DirectoryMonitorService? _monitor;
    private string _currentPath = "";
    private bool _isLoading;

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

    // ---- Navigazione ----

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

    // ---- Monitoraggio della directory ----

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

    /// <summary>Aggiorna l'intervallo di monitoraggio (dalle impostazioni).</summary>
    public void UpdateRefreshInterval(int seconds) => _monitor?.SetRefreshInterval(seconds);

    public override void RefreshContent()
    {
        _monitor?.RefreshNow();
        if (string.IsNullOrEmpty(_currentPath)) { Items.Clear(); ItemsView.Clear(); return; }
        LoadDirectory(_currentPath, recordHistory: false);
    }

    /// <summary>
    /// Carica il contenuto della directory su thread di background:
    /// l'interfaccia non si blocca mai, nemmeno con directory di rete
    /// irraggiungibili o con migliaia di elementi.
    /// </summary>
    private void LoadDirectory(string path, bool recordHistory)
    {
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
                    // Potrebbe essere tornata disponibile: riprova una volta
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
                            // Elemento singolo non leggibile: salta, non bloccare tutto
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                // Directory di rete irraggiungibile, permessi negati, ecc.
                App.Log?.Warn($"Lettura di {capturedPath} fallita: {ex.Message}");
                available = false;
            }

            Owner.Dispatcher.BeginInvoke(() =>
            {
                _isLoading = false;
                if (!capturedPath.Equals(_currentPath, StringComparison.OrdinalIgnoreCase))
                    return; // nel frattempo l'utente ha navigato altrove

                IsDirectoryAvailable = available;

                Items.Clear();
                foreach (var item in loaded) Items.Add(item);

                // Carica le icone in modo asincrono (dalla cache)
                foreach (var item in Items)
                    _ = item.LoadIconAsync(Owner.IconCache, IconSize);

                RefreshView();
            });
        });
    }

    private bool _isDirectoryAvailable = true;
    /// <summary>false se la directory è temporaneamente irraggiungibile.</summary>
    public bool IsDirectoryAvailable
    {
        get => _isDirectoryAvailable;
        set { if (SetProperty(ref _isDirectoryAvailable, value)) OnPropertyChanged(nameof(ShowUnavailableMessage)); }
    }

    public override bool ShowUnavailableMessage => !IsDirectoryAvailable && !string.IsNullOrEmpty(_currentPath);

    // ---- Operazioni sui file reali (copia/spostamento) ----

    /// <summary>
    /// Copia o sposta un elemento nella directory corrente.
    /// Operazione ESPLICITA sui file reali: richiesta conferma all'utente.
    /// </summary>
    private void CopyOrMoveItem(PaneItemViewModel? item, bool copy)
    {
        if (item == null || string.IsNullOrEmpty(_currentPath) || !Directory.Exists(_currentPath)) return;

        string source = item.Path;
        string dest = System.IO.Path.Combine(_currentPath, item.Name);

        // Non toccare file già presenti
        if (File.Exists(dest) || Directory.Exists(dest))
        {
            Owner.ShowInfo("Esiste già un elemento con lo stesso nome nella directory.");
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
            if (copy)
            {
                if (item.IsDirectory) CopyDirectoryRecursive(source, dest);
                else File.Copy(source, dest);
            }
            else
            {
                if (item.IsDirectory) Directory.Move(source, dest);
                else File.Move(source, dest);
            }
            App.Log?.Info($"{(copy ? "Copia" : "Spostamento")} di {source} in {dest} eseguita su conferma utente.");
            LoadDirectory(_currentPath, recordHistory: false);
        }
        catch (Exception ex)
        {
            App.Log?.Error("Operazione su file reale fallita", ex);
            Owner.ShowError(ex.Message);
        }
    }

    /// <summary>Sposta un elemento della directory nel Cestino (recuperabile):
    /// in 0.1.0 non esiste alcuna cancellazione definitiva dei file.</summary>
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
                return; // già non presente: niente da fare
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
    /// Gestisce file/cartelle rilasciati da Explorer sul riquadro:
    /// l'operazione sui file reali (copia o spostamento) è esplicita
    /// e richiede conferma (Sì = copia, No = sposta, Annulla = esci).
    /// </summary>
    public void AddDroppedFiles(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0) return;

        // Il riquadro non ha ancora una directory associata: chiedi di impostarne
        // una e, se l'utente conferma, riprova il rilascio con gli stessi file.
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
            AddDroppedFiles(paths); // riprova ora che la directory è stata impostata
            return;
        }

        // La directory memorizzata non esiste più (spostata/rimossa): avvisa.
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
        foreach (var source in paths)
        {
            try
            {
                string name = System.IO.Path.GetFileName(source.TrimEnd(System.IO.Path.DirectorySeparatorChar));
                if (string.IsNullOrEmpty(name)) continue;
                string dest = System.IO.Path.Combine(_currentPath, name);
                if (File.Exists(dest) || Directory.Exists(dest)) continue; // non toccare file esistenti

                if (copy)
                {
                    if (Directory.Exists(source)) CopyDirectoryRecursive(source, dest);
                    else File.Copy(source, dest);
                }
                else
                {
                    if (Directory.Exists(source)) Directory.Move(source, dest);
                    else File.Move(source, dest);
                }
                done++;
            }
            catch (Exception ex)
            {
                App.Log?.Warn($"Rilascio di {source} fallito: {ex.Message}");
            }
        }
        App.Log?.Info($"Rilascio completato: {done}/{paths.Count} elementi ({(copy ? "copia" : "spostamento")}) in {_currentPath}.");
        LoadDirectory(_currentPath, recordHistory: false);
    }
}