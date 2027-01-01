using SuperGrouper.Models;

namespace SuperGrouper.ViewModels;

/// <summary>
/// Virtual pane: logical container of REFERENCES to original items
/// (applications, executables, documents, shortcuts, network resources, URLs).
/// It does not correspond to a physical directory and never modifies files.
/// </summary>
public sealed class VirtualPaneViewModel : PaneViewModelBase
{
    public VirtualPaneViewModel(MainViewModel owner, PaneConfig config) : base(owner, config)
    {
        InitCommands();
        AddItems(Config.Items);   // loads the persisted references
    }

    public override void AddItems(IEnumerable<string> paths)
    {
        base.AddItems(paths);
        // Persists the references
        Config.Items = Items.Select(i => i.Path).ToList();
        RaiseItemsChanged();
    }

    public override void RemoveItem(PaneItemViewModel? item)
    {
        base.RemoveItem(item);
        // Persists the removal of the reference (otherwise it would reappear on restart)
        Config.Items = Items.Select(i => i.Path).ToList();
        // The customization belongs to the reference: without this the override
        // record would stay in layout.json forever, and re-adding the same path
        // would silently resurrect an icon or label the user deleted long ago.
        if (item != null) Config.ItemOverrides.Remove(item.Path);
    }

    public override void MoveItem(PaneItemViewModel? item, int delta)
    {
        base.MoveItem(item, delta);
        // Persists the manual order too: without this, after reordering the
        // references would be saved in the old order (lost on restart).
        Config.Items = Items.Select(i => i.Path).ToList();
    }

    public override void MoveItemTo(PaneItemViewModel? item, PaneItemViewModel? target)
    {
        base.MoveItemTo(item, target);
        Config.Items = Items.Select(i => i.Path).ToList();
    }

    public override void RefreshContent()
    {
        base.RefreshContent();
        Config.Items = Items.Select(i => i.Path).ToList();
        RaiseItemsChanged();
    }
}