using System.Windows;
namespace SpikeCut;
public partial class Guide : Window
{
    public Guide(Window owner)
    {
        Owner = owner;
        InitializeComponent();
        Loaded += (_,_) => Motion.Reveal((UIElement)Content,0,-12,355);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
    }
}
