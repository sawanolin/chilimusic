using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.ComponentModel;

namespace ChiliMusic;

public sealed class SeatSwitch : UniformGrid
{
    private PlayerViewModel? _vm;
    public SeatSwitch()
    {
        Rows=1; Height=20;
        for(int i=0;i<3;i++)
        {
            int index=i;
            var button=new Button { Content=PlayerViewModel.SeatNames[i],Padding=new Thickness(0),Margin=new Thickness(1,0,1,0),
                Height=20,FontSize=11,BorderThickness=new Thickness(0) };
            button.Click+=(_,_)=>{
                try { _vm?.QuickSeat(index); }
                catch(ArgumentException e) { if (_vm!=null) _vm.Status=e.Message; MessageBox.Show(e.Message,"听音位置"); }
            };
            Children.Add(button);
        }
        Loaded+=(_,_)=>Connect(DataContext as PlayerViewModel);
        DataContextChanged+=(_,_)=>{ if (IsLoaded) Connect(DataContext as PlayerViewModel); };
        Unloaded+=(_,_)=>Connect(null);
    }
    private void Connect(PlayerViewModel? vm)
    {
        if (_vm!=null) _vm.PropertyChanged-=Refresh;
        _vm=vm;
        if (_vm==null) return;
        _vm.PropertyChanged+=Refresh; Refresh(null,new(nameof(PlayerViewModel.Room)));
    }
    private void Refresh(object? sender,PropertyChangedEventArgs e)
    {
        if (_vm==null || e.PropertyName is not (nameof(PlayerViewModel.Room) or nameof(PlayerViewModel.MobileOutput))) return;
        var tips=_vm.SeatTips;
        for(int i=0;i<Children.Count;i++)
        {
            var b=(Button)Children[i]; bool selected=_vm.Room.Seat==i;
            b.ToolTip=tips[i]+(_vm.MobileOutput ? " · 仅影响电脑输出" : "");
            b.FontWeight=selected ? FontWeights.Bold : FontWeights.Normal;
            b.SetResourceReference(Button.ForegroundProperty, "TextBrush");
            System.Windows.Automation.AutomationProperties.SetName(b, $"{b.Content}{(selected ? "，当前听音位置" : "")}");
        }
    }
}
