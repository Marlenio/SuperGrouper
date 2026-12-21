using System.Windows;

namespace SuperGrouper.Views;

/// <summary>"About" window: name, version, license, development note.</summary>
public partial class AboutWindow : Window
{
    public AboutWindow()
    {
        InitializeComponent();
        VersionRun.Text = AppInfo.FullVersion;
    }

    private void CloseClick(object sender, RoutedEventArgs e) => Close();
}