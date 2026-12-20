using System.Windows;

namespace SuperGrouper.Views;

/// <summary>Dialogo minimale per l'inserimento di un testo (rinomina).</summary>
public partial class InputDialog : Window
{
    public string Result { get; private set; } = "";

    public InputDialog(string prompt, string initialValue)
    {
        InitializeComponent();
        PromptText.Text = prompt;
        InputBox.Text = initialValue;
        InputBox.SelectAll();
        InputBox.Focus();
    }

    private void OkClick(object sender, RoutedEventArgs e)
    {
        Result = InputBox.Text;
        DialogResult = true;
    }
}