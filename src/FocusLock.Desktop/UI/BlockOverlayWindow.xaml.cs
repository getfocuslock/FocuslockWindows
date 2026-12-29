using System.Windows;
using FocusLock.Desktop.Core;

namespace FocusLock.Desktop.UI
{
    public partial class BlockOverlayWindow : Window
    {
        private readonly string _procName;

        public BlockOverlayWindow(string procName, string displayName, string reason, bool allowSnooze)
        {
            InitializeComponent();
            _procName = procName;
            TitleText.Text = $"{displayName} is blocked";
            ReasonText.Text = reason;
            SnoozeBtn.Visibility = allowSnooze ? Visibility.Visible : Visibility.Collapsed;
        }

        private void OnBackClick(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void OnSnoozeClick(object sender, RoutedEventArgs e)
        {
            DesktopBlockerEngine.GrantFiveMinuteSnooze(_procName);
            Close();
        }
    }
}
