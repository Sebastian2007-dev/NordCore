using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;

namespace NordCore.App;

/// <summary>Lässt alle Listen und Texte beim Drehen des Mausrads gleiten statt springen.</summary>
internal static class SmoothScroll
{
    private const double PixelsPerLine = 30;

    private static readonly DependencyProperty OffsetProperty = DependencyProperty.RegisterAttached(
        "Offset", typeof(double), typeof(SmoothScroll), new PropertyMetadata(0.0, (target, e) => ((ScrollViewer)target).ScrollToVerticalOffset((double)e.NewValue)));

    private static readonly DependencyProperty TargetProperty = DependencyProperty.RegisterAttached("Target", typeof(double?), typeof(SmoothScroll));

    public static void Register() =>
        EventManager.RegisterClassHandler(typeof(ScrollViewer), UIElement.MouseWheelEvent, new MouseWheelEventHandler(OnWheel));

    private static void OnWheel(object sender, MouseWheelEventArgs e)
    {
        var viewer = (ScrollViewer)sender;
        // Zeilenweise scrollende Listen kennen keine Zwischenschritte.
        if (e.Handled || viewer.ScrollableHeight <= 0 || viewer.CanContentScroll)
        {
            return;
        }

        e.Handled = true;
        var lines = SystemParameters.WheelScrollLines;
        var step = lines < 0 ? viewer.ViewportHeight : lines * PixelsPerLine;
        var from = viewer.VerticalOffset;
        // Schnelles Drehen zählt vom Ziel aus weiter, sonst ginge Weg verloren.
        var to = Math.Clamp(((double?)viewer.GetValue(TargetProperty) ?? from) - (e.Delta / 120.0 * step), 0, viewer.ScrollableHeight);
        if (!SystemParameters.ClientAreaAnimation)
        {
            viewer.ScrollToVerticalOffset(to);
            return;
        }

        viewer.SetValue(TargetProperty, to);
        var animation = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(220))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop,
        };
        animation.Completed += (_, _) =>
        {
            // Eine ältere Bewegung wurde schon von einer neuen abgelöst.
            if ((double?)viewer.GetValue(TargetProperty) == to)
            {
                viewer.ClearValue(TargetProperty);
            }
        };
        viewer.SetValue(OffsetProperty, to);
        viewer.BeginAnimation(OffsetProperty, animation);
    }
}
