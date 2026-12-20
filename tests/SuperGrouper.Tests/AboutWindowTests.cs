using System.Threading;
using SuperGrouper.Views;
using Xunit;

namespace SuperGrouper.Tests;

/// <summary>
/// Test di regressione per la finestra "Informazioni" (menu tray).
/// Run.Text è TwoWay per impostazione predefinita in WPF e l'indicizzatore
/// di Loc è in sola lettura: senza Mode=OneWay la binding fallisce in
/// InitializeComponent con "A TwoWay or OneWayToSource binding cannot work
/// on the read-only property 'Item'". La finestra deve potersi istanziare
/// senza eccezioni.
/// </summary>
public sealed class AboutWindowTests
{
    [Fact]
    public void AboutWindow_CanBeInstantiated()
    {
        Exception? error = null;

        var thread = new Thread(() =>
        {
            try
            {
                // La finestra usa StaticResource DialogButton, definito in
                // Styles.xaml e fuso in Application.Resources dall'app reale.
                var app = new System.Windows.Application();
                app.Resources.MergedDictionaries.Add(new System.Windows.ResourceDictionary
                {
                    Source = new Uri("pack://application:,,,/SuperGrouper;component/Resources/Styles.xaml")
                });

                // La costruzione attiva le binding: qui si manifesterebbe il bug.
                var window = new AboutWindow();
                Assert.NotNull(window);
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join(TimeSpan.FromSeconds(30));

        Assert.Null(error);
    }
}