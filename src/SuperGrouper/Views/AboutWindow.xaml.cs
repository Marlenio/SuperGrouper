using System.Windows;

namespace SuperGrouper.Views;

/// <summary>Finestra "Informazioni": nome, versione, licenza, nota sullo sviluppo.</summary>
public partial class AboutWindow : Window
{
    public AboutWindow()
    {
        InitializeComponent();
        VersionRun.Text = AppInfo.FullVersion;
    }

    private void CloseClick(object sender, RoutedEventArgs e) => Close();
}