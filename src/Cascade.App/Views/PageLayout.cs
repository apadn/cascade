using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Cascade.App.Views;

/// <summary>
/// Keeps a page's content column at a readable width and horizontally centered.
/// A StackPanel does not stretch its children on its own, so the column width is
/// resolved from the scroll viewport instead of relying on layout alignment.
/// </summary>
internal static class PageLayout
{
    public static void Constrain(ScrollViewer scroller, FrameworkElement content, double maxWidth)
    {
        void Apply()
        {
            var available = scroller.ViewportWidth;
            if (double.IsNaN(available) || available <= 0)
            {
                available = scroller.ActualWidth - scroller.Padding.Left - scroller.Padding.Right;
            }

            if (double.IsNaN(available) || available <= 0) return;

            var target = Math.Round(Math.Min(maxWidth, available));
            if (double.IsNaN(content.Width) || Math.Abs(content.Width - target) > 0.5) content.Width = target;
        }

        scroller.SizeChanged += (_, _) => Apply();
        scroller.EffectiveViewportChanged += (_, _) => Apply();
        scroller.Loaded += (_, _) => Apply();
        Apply();
    }
}
