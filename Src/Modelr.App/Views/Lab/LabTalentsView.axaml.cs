using Avalonia.Controls;
using Modelr.App.ViewModels.Lab;

namespace Modelr.App.Views.Lab;

public sealed partial class LabTalentsView : UserControl
{
    public LabTalentsView()
    {
        InitializeComponent();
        Tree.Learn += talent => Talents?.Learn(talent);
        Tree.Unlearn += talent => Talents?.Unlearn(talent);
        Tree.Pointed += talent => Talents?.Point(talent);
    }

    private LabTalentsViewModel? Talents => DataContext as LabTalentsViewModel;
}
