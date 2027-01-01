using System.Threading;
using SuperGrouper.Views;
using Xunit;

namespace SuperGrouper.Tests;

/// <summary>
/// Regression test for the "About" window (tray menu).
/// Run.Text is TwoWay by default in WPF and Loc's indexer is read-only:
/// without Mode=OneWay the binding fails in InitializeComponent with
/// "A TwoWay or OneWayToSource binding cannot work
/// on the read-only property 'Item'". The window must be instantiable
/// without exceptions.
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
                // The window uses StaticResource DialogButton, defined in
                // Styles.xaml and merged into Application.Resources by the real app.
                var app = new System.Windows.Application();
                app.Resources.MergedDictionaries.Add(new System.Windows.ResourceDictionary
                {
                    Source = new Uri("pack://application:,,,/SuperGrouper;component/Resources/Styles.xaml")
                });

                // Construction activates the bindings: this is where the bug would surface.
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
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "The About window thread did not terminate.");

        Assert.Null(error);
    }
}