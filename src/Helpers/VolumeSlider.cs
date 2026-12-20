using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace ChiliMusic;

public sealed class VolumeSlider : Slider
{
    public VolumeSlider()
    {
        SetResourceReference(StyleProperty, typeof(Slider));
        VerticalAlignment = VerticalAlignment.Center;
        Height = 22;
        Maximum = 100;
        SmallChange = 1;
        LargeChange = 5;
        IsMoveToPointEnabled = true;
        AutoToolTipPlacement = System.Windows.Controls.Primitives.AutoToolTipPlacement.TopLeft;
        AutomationProperties.SetName(this, "音量");
        SetBinding(ValueProperty, new Binding(nameof(PlayerViewModel.Volume))
        {
            Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged
        });
        var tip = new TextBlock();
        tip.SetBinding(TextBlock.TextProperty, new Binding(nameof(Value))
            { Source = this, StringFormat = "音量 {0:0}% · 滚轮调整" });
        ToolTip = tip;
    }

    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
        if (DataContext is PlayerViewModel vm && e.Delta != 0)
        {
            vm.Volume += Math.Sign(e.Delta) * LargeChange;
            e.Handled = true;
        }
        base.OnPreviewMouseWheel(e);
    }
}
