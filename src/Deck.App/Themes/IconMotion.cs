using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Deck.Core.Edge;

namespace Deck.App.Themes;

/// <summary>Makes a bar button's icon grow under the pointer, give way when pressed and hop when used.</summary>
public static class IconMotion
{
    public static readonly DependencyProperty IsOnProperty = DependencyProperty.RegisterAttached(
        "IsOn", typeof(bool), typeof(IconMotion), new PropertyMetadata(false, OnTurnedOn));

    /// <summary>The bar's side. Icons hop away from it.</summary>
    public static Side Side { get; set; } = Side.Right;

    public static bool GetIsOn(DependencyObject on) => (bool)on.GetValue(IsOnProperty);
    public static void SetIsOn(DependencyObject on, bool value) => on.SetValue(IsOnProperty, value);

    private static void OnTurnedOn(DependencyObject on, DependencyPropertyChangedEventArgs e)
    {
        if (on is ButtonBase button && e.NewValue is true)
            _ = new Icon(button);
    }

    private sealed class Icon
    {
        private readonly ButtonBase button;
        private readonly ScaleTransform scale = new();
        private readonly TranslateTransform place = new();
        private readonly MovingNumber size;
        private readonly MovingNumber hop;

        public Icon(ButtonBase button)
        {
            this.button = button;
            size = new(1, s => scale.ScaleX = scale.ScaleY = s);
            hop = new(0, d => (place.X, place.Y) = Side switch
            {
                Side.Left => (d, 0.0),
                Side.Right => (-d, 0),
                Side.Top => (0, d),
                _ => (0, -d),
            });
            button.Loaded += (_, _) => Attach();
            button.MouseEnter += (_, _) => size.Go(1.2, Mover.Choice.Lift);
            button.MouseLeave += (_, _) => size.Go(1, Mover.Choice.Lift);
            button.PreviewMouseLeftButtonDown += (_, _) => size.Go(0.84, Mover.Choice.Press);
            button.PreviewMouseLeftButtonUp += (_, _) => Release();
            button.LostMouseCapture += (_, _) => Release();
            button.Click += (_, _) => hop.Push(150, Mover.Choice.Hop);
        }

        private void Release() => size.Go(button.IsMouseOver ? 1.2 : 1, Mover.Choice.Lift);

        private void Attach()
        {
            if (button.Template?.FindName("Art", button) is not UIElement art)
                return;
            art.RenderTransformOrigin = new(0.5, 0.5);
            art.RenderTransform = new TransformGroup { Children = { scale, place } };
        }
    }
}
