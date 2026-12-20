using System.IO;
using SuperGrouper.Models;
using SuperGrouper.ViewModels;
using Xunit;

namespace SuperGrouper.Tests;

/// <summary>
/// Test automatici dell'ordinamento e del filtro degli elementi dei riquadri
/// (logica pura, senza GUI — requisiti §19).
/// </summary>
public sealed class PaneSorterTests
{
    private static PaneItemViewModel Item(string name, long size = 0, DateTime? modified = null, int manual = 0)
        => new()
        {
            Path = Path.Combine(@"C:\Test", name),
            Size = size,
            Modified = modified ?? new DateTime(2026, 1, 1),
            ManualOrder = manual
        };

    [Fact]
    public void SortByName_Ascending()
    {
        var items = new[] { Item("banana.txt"), Item("mela.txt"), Item("arancia.txt") };

        var sorted = PaneSorter.Sort(items, SortField.Name, SortDirection.Ascending);

        Assert.Equal(new[] { "arancia.txt", "banana.txt", "mela.txt" }, sorted.Select(i => i.Name));
    }

    [Fact]
    public void SortByName_Descending()
    {
        var items = new[] { Item("banana.txt"), Item("mela.txt"), Item("arancia.txt") };

        var sorted = PaneSorter.Sort(items, SortField.Name, SortDirection.Descending);

        Assert.Equal(new[] { "mela.txt", "banana.txt", "arancia.txt" }, sorted.Select(i => i.Name));
    }

    [Fact]
    public void SortBySize()
    {
        var items = new[] { Item("c.txt", 300), Item("a.txt", 100), Item("b.txt", 200) };

        var sorted = PaneSorter.Sort(items, SortField.Size, SortDirection.Ascending);

        Assert.Equal(new long[] { 100, 200, 300 }, sorted.Select(i => i.Size));
    }

    [Fact]
    public void SortByModified()
    {
        var items = new[]
        {
            Item("tardo.txt", modified: new DateTime(2026, 3, 1)),
            Item("precoce.txt", modified: new DateTime(2026, 1, 1)),
            Item("medio.txt", modified: new DateTime(2026, 2, 1))
        };

        var sorted = PaneSorter.Sort(items, SortField.Modified, SortDirection.Ascending);

        Assert.Equal(new[] { "precoce.txt", "medio.txt", "tardo.txt" }, sorted.Select(i => i.Name));
    }

    [Fact]
    public void SortByManual_RespectsManualOrder()
    {
        var items = new[] { Item("ultimo.txt", manual: 3), Item("primo.txt", manual: 1), Item("secondo.txt", manual: 2) };

        var sorted = PaneSorter.Sort(items, SortField.Manual, SortDirection.Ascending);

        Assert.Equal(new[] { "primo.txt", "secondo.txt", "ultimo.txt" }, sorted.Select(i => i.Name));
    }

    [Fact]
    public void SortByType_GroupsByExtensionThenName()
    {
        var items = new[] { Item("zebra.png"), Item("alpha.txt"), Item("beta.png") };

        var sorted = PaneSorter.Sort(items, SortField.Type, SortDirection.Ascending);

        // .png prima di .txt; a parità di estensione, ordine alfabetico
        Assert.Equal(new[] { "beta.png", "zebra.png", "alpha.txt" }, sorted.Select(i => i.Name));
    }

    [Fact]
    public void Sort_DoesNotMutateOriginalCollection()
    {
        var items = new List<PaneItemViewModel> { Item("b.txt"), Item("a.txt") };

        PaneSorter.Sort(items, SortField.Name, SortDirection.Ascending);

        Assert.Equal(new[] { "b.txt", "a.txt" }, items.Select(i => i.Name));
    }

    [Fact]
    public void Filter_MatchesNameOrPath()
    {
        var items = new[] { Item("rapporto.docx"), Item("foto.jpg"), Item("note.txt") };

        var result = PaneSorter.Filter(items, "rap");

        Assert.Single(result);
        Assert.Equal("rapporto.docx", result[0].Name);
    }

    [Fact]
    public void Filter_EmptyQuery_ReturnsAll()
    {
        var items = new[] { Item("a.txt"), Item("b.txt") };

        Assert.Equal(2, PaneSorter.Filter(items, "").Count);
        Assert.Equal(2, PaneSorter.Filter(items, "   ").Count);
    }

    [Fact]
    public void Filter_IsCaseInsensitive()
    {
        var items = new[] { Item("Rapporto.docx") };

        Assert.Single(PaneSorter.Filter(items, "RAPPORTO"));
    }
}