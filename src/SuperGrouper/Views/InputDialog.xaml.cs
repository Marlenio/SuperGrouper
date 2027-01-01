using System.Windows;
using System.Windows.Input;

namespace SuperGrouper.Views;

/// <summary>Minimal dialog for entering text (rename).</summary>
public partial class InputDialog : Window
{
    public string Result { get; private set; } = "";

    public InputDialog(string prompt, string initialValue)
    {
        InitializeComponent();
        PromptText.Text = prompt;
        InputBox.Text = initialValue;
        // Focus is requested when the window is shown: calling Focus() in the
        // constructor does nothing, because the window has no HWND yet, so the
        // text box never received the caret and Enter did not confirm.
        Loaded += (s, e) =>
        {
            InputBox.Focus();
            InputBox.SelectAll();
            InputBox.Select(0, InputBox.Text.Length);
            Keyboard.Focus(InputBox);
        };
    }

    private void OkClick(object sender, RoutedEventArgs e)
    {
        Result = InputBox.Text;
        DialogResult = true;
    }
}