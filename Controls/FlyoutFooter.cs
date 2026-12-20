using System.Windows;
using System.Windows.Controls;

namespace NetworkTray7.Controls
{
    /// <summary>
    /// The bottom panel of a flyout that holds the links ("Open Network and
    /// Sharing Center" etc.). Look is defined in Themes/Generic.xaml.
    /// </summary>
    public class FlyoutFooter : ContentControl
    {
        static FlyoutFooter()
        {
            DefaultStyleKeyProperty.OverrideMetadata(typeof(FlyoutFooter),
                new FrameworkPropertyMetadata(typeof(FlyoutFooter)));
        }
    }
}
