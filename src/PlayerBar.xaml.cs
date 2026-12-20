using System.Windows;
namespace ChiliMusic;
public partial class PlayerBar : UserControl
{
    public static readonly DependencyProperty ShowUtilitiesProperty = DependencyProperty.Register(nameof(ShowUtilities), typeof(bool), typeof(PlayerBar), new PropertyMetadata(true));
    public bool ShowUtilities { get => (bool)GetValue(ShowUtilitiesProperty); set => SetValue(ShowUtilitiesProperty, value); }
    public PlayerBar() => InitializeComponent();
}
