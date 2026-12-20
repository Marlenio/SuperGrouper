using SuperGrouper.Models;

namespace SuperGrouper.ViewModels;

/// <summary>
/// Riquadro virtuale: contenitore logico di RIFERIMENTI a contenuti originali
/// (applicazioni, eseguibili, documenti, collegamenti, risorse di rete, URL).
/// Non corrisponde a una directory fisica e non modifica mai i file.
/// </summary>
public sealed class VirtualPaneViewModel : PaneViewModelBase
{
    public VirtualPaneViewModel(MainViewModel owner, PaneConfig config) : base(owner, config)
    {
        InitCommands();
        AddItems(Config.Items);   // carica i riferimenti persistiti
    }

    public override void AddItems(IEnumerable<string> paths)
    {
        base.AddItems(paths);
        // Persiste i riferimenti
        Config.Items = Items.Select(i => i.Path).ToList();
        RaiseItemsChanged();
    }

    public override void RemoveItem(PaneItemViewModel? item)
    {
        base.RemoveItem(item);
        // Persiste la rimozione del riferimento (altrimenti riapparirebbe al riavvio)
        Config.Items = Items.Select(i => i.Path).ToList();
    }

    public override void RefreshContent()
    {
        base.RefreshContent();
        Config.Items = Items.Select(i => i.Path).ToList();
        RaiseItemsChanged();
    }
}