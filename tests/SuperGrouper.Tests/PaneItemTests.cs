using System.IO;
using SuperGrouper.Models;
using SuperGrouper.Services;
using SuperGrouper.ViewModels;
using Xunit;

namespace SuperGrouper.Tests;

/// <summary>
/// Automated tests for pane items: size formatting,
/// reference existence checks (never modifying the files),
/// URL detection, extensions (requirements §19).
/// </summary>
public sealed class PaneItemTests : IDisposable
{
    private readonly string _tempDir;

    public PaneItemTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "SuperGrouperItemTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    // ---- SizeText ----

    [Fact]
    public void SizeText_FormatsReadableUnits()
    {
        // The decimal separator depends on the system culture:
        // compare against the same formatting expected from the implementation.
        var ci = System.Globalization.CultureInfo.CurrentCulture;
        string Kb(double v) => v.ToString("0.#", ci) + " KB";
        string Mb(double v) => v.ToString("0.#", ci) + " MB";
        string Gb(double v) => v.ToString("0.#", ci) + " GB";

        Assert.Equal("0 B", Item(0).SizeText);
        Assert.Equal("512 B", Item(512).SizeText);
        Assert.Equal("1 KB", Item(1024).SizeText);
        Assert.Equal(Kb(1.5), Item(1536).SizeText);
        Assert.Equal("1 MB", Item(1048576).SizeText);
        Assert.Equal(Mb(5), Item(5 * 1048576).SizeText);
        Assert.Equal(Gb(1.5), Item(1610612736).SizeText);
    }

    private static PaneItemViewModel Item(long size) => new() { Path = @"C:\Test\file.txt", Size = size };

    [Fact]
    public void SizeText_DirectoryIsEmpty()
    {
        var item = new PaneItemViewModel { Path = @"C:\Test\cartella", IsDirectory = true, Size = 12345 };
        Assert.Equal("", item.SizeText);
    }

    // ---- VerifyExists (references never touch the files) ----

    [Fact]
    public void VerifyExists_ExistingFile_IsTrueAndReadsMetadata()
    {
        string file = Path.Combine(_tempDir, "documento.txt");
        File.WriteAllText(file, "contenuto di prova");

        var item = new PaneItemViewModel { Path = file };
        item.VerifyExists();

        Assert.True(item.Exists);
        Assert.False(item.IsDirectory);
        Assert.Equal(new FileInfo(file).Length, item.Size);
    }

    [Fact]
    public void VerifyExists_ExistingDirectory_IsTrue()
    {
        var item = new PaneItemViewModel { Path = _tempDir };
        item.VerifyExists();

        Assert.True(item.Exists);
        Assert.True(item.IsDirectory);
    }

    [Fact]
    public void VerifyExists_MissingFile_IsFalse()
    {
        var item = new PaneItemViewModel { Path = Path.Combine(_tempDir, "inesistente.txt") };
        item.VerifyExists();

        Assert.False(item.Exists);
    }

    [Fact]
    public void VerifyExists_NeverModifiesOriginalFiles()
    {
        string file = Path.Combine(_tempDir, "intatto.txt");
        File.WriteAllText(file, "prima");
        DateTime before = File.GetLastWriteTime(file);

        var item = new PaneItemViewModel { Path = file };
        item.VerifyExists();
        item.VerifyExists();

        Assert.Equal("prima", File.ReadAllText(file));
        Assert.Equal(before, File.GetLastWriteTime(file));
    }

    // ---- URLs and names ----

    [Theory]
    [InlineData("https://example.com", true)]
    [InlineData("http://example.com", true)]
    [InlineData(@"C:\Collegamenti\sito.url", true)]
    [InlineData(@"C:\Documenti\note.txt", false)]
    public void IsUrl_DetectsLinks(string path, bool expected)
    {
        Assert.Equal(expected, new PaneItemViewModel { Path = path }.IsUrl);
    }

    [Fact]
    public void Name_IsFileName()
    {
        var item = new PaneItemViewModel { Path = @"C:\Documenti\relazione.docx" };
        Assert.Equal("relazione.docx", item.Name);
    }

    [Fact]
    public void Extension_IsLowerCaseWithDot()
    {
        var item = new PaneItemViewModel { Path = @"C:\Documenti\Immagine.JPG" };
        Assert.Equal(".jpg", item.Extension);
    }

    // ---- Icon size per view mode (desktop convention 32/48/64) ----

    [Theory]
    [InlineData(ViewMode.SmallIcons, 32)]
    [InlineData(ViewMode.MediumIcons, 48)]
    [InlineData(ViewMode.LargeIcons, 64)]
    [InlineData(ViewMode.List, 16)]
    public void IconSizeFor_MapsViewModes(ViewMode mode, int expected)
    {
        Assert.Equal(expected, IconCacheService.IconSizeFor(mode));
    }

    // ---- Cloning the configuration ----

    [Fact]
    public void PaneConfig_Clone_IsIndependent()
    {
        var original = new PaneConfig
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = "Originale",
            Items = new List<string> { @"C:\a.txt" }
        };

        var clone = original.Clone();
        clone.Name = "Duplicato";
        clone.Items.Add(@"C:\b.txt");

        // The duplicate does not share state with the original
        Assert.Equal("Originale", original.Name);
        Assert.Single(original.Items);
        Assert.Equal(2, clone.Items.Count);
        // The Id is regenerated by the caller (duplicate pane)
        Assert.Equal(original.Id, clone.Id);
    }

    // ---- Removing references (deleting icons in virtual panes) ----

    [Fact]
    public void RemoveItem_RemovesReference_KeepsOriginalFile()
    {
        string file = Path.Combine(_tempDir, "da-rimuovere.txt");
        File.WriteAllText(file, "contenuto");

        var owner = new MainViewModel(new Logger(Path.Combine(_tempDir, "test.log")));
        var config = new PaneConfig
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = "Test",
            Kind = PaneKind.Virtual
        };
        var vm = new VirtualPaneViewModel(owner, config);

        vm.AddItems(new[] { file });
        Assert.Single(vm.Items);

        vm.RemoveItem(vm.Items[0]);

        Assert.Empty(vm.Items);
        // The original file is never touched
        Assert.True(File.Exists(file));
        Assert.Equal("contenuto", File.ReadAllText(file));
        // The reference is also removed from the persisted configuration
        Assert.DoesNotContain(file, config.Items);
    }
}