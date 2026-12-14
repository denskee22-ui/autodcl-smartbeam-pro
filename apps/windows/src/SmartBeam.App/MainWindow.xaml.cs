using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SmartBeam.App.ViewModels;

namespace SmartBeam.App;

public partial class MainWindow : Window
{
    public MainWindow() => InitializeComponent();

    /// <summary>Arrow keys adjust the SIMULATED beam on the live aiming page (Shift = coarse steps).</summary>
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (DataContext is not ShellViewModel { Current: LiveAimingViewModel live } || !live.IsSim) return;
        if (Keyboard.FocusedElement is TextBox) return;
        bool coarse = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        switch (e.Key)
        {
            case Key.Up: live.Nudge(1, 0, coarse); e.Handled = true; break;
            case Key.Down: live.Nudge(-1, 0, coarse); e.Handled = true; break;
            case Key.Left: live.Nudge(0, -1, coarse); e.Handled = true; break;
            case Key.Right: live.Nudge(0, 1, coarse); e.Handled = true; break;
        }
    }
}
