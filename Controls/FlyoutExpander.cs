using System.Windows;
using System.Windows.Controls;

namespace NetworkTray7.Controls
{
    /// <summary>
    /// A flyout section (one per network adapter): a header row with the title on
    /// the left and the Aero round chevron button on the right; the content shows
    /// below it when expanded. Look is defined in Themes/Generic.xaml.
    /// </summary>
    public class FlyoutExpander : Expander
    {
        static FlyoutExpander()
        {
            DefaultStyleKeyProperty.OverrideMetadata(typeof(FlyoutExpander),
                new FrameworkPropertyMetadata(typeof(FlyoutExpander)));
        }
    }
}
