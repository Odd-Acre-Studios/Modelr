using System.ComponentModel;
using System.Globalization;
using Avalonia;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Modelr.App.Services;
using Modelr.Client.Prints;
using Modelr.Core.Settings;
using Modelr.Molds;
using MoldKit;

namespace Modelr.App.ViewModels.Molds;

/// <summary>A pottery mold from a ball or a file: what was typed, a side view of it, and the mold that was made.</summary>
public sealed partial class MoldsViewModel : ObservableObject
{
    private static readonly MoldSettings Usual = new();

    /// <summary>Changing any of these makes another mold, so the one shown no longer goes with them.</summary>
    private static readonly HashSet<string> Inputs =
    [
        nameof(IsBall), nameof(BallWidth), nameof(BallHeight), nameof(File), nameof(Unit), nameof(Shrinkage), nameof(CoreWidth),
        nameof(RailGap), nameof(CoreGap), nameof(SeamGap), nameof(ThreadGap), nameof(BedWidth), nameof(BedDepth), nameof(BedHeight),
    ];

    private readonly AppHost _host;
    private CancellationTokenSource? _cancel;
    private int _drawings;

    public MoldsViewModel(AppHost host)
    {
        _host = host;
        MoldPreferences saved = host.Settings.Molds;
        Shrinkage = Text(saved.ShrinkagePercent);
        RailGap = Text(saved.RailGap ?? Usual.RailSideGap);
        CoreGap = Text(saved.CoreGap ?? Usual.CoreFaceGap);
        SeamGap = Text(saved.SeamGap ?? Usual.SeamGap);
        ThreadGap = Text(saved.ThreadGap ?? Usual.ThreadGap);
        (BedWidth, BedDepth, BedHeight) = (Text(saved.Bed.Width), Text(saved.Bed.Depth), Text(saved.Bed.Height));
        _ = DrawAsync();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFile))]
    public partial bool IsBall { get; set; } = true;

    public bool IsFile
    {
        get => !IsBall;
        set => IsBall = !value;
    }

    [ObservableProperty]
    public partial string BallWidth { get; set; } = "160";

    [ObservableProperty]
    public partial string BallHeight { get; set; } = "120";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FileText), nameof(HasUnit))]
    public partial ShapeFile? File { get; private set; }

    public string FileText => File?.Name ?? "No file chosen";

    public bool HasUnit => File?.HasUnit == true;

    public IReadOnlyList<LengthUnit> Units => LengthUnit.All;

    [ObservableProperty]
    public partial LengthUnit Unit { get; set; } = LengthUnit.All[0];

    [ObservableProperty]
    public partial string Shrinkage { get; set; }

    /// <summary>Empty: the smallest that lets every piece out.</summary>
    [ObservableProperty]
    public partial string CoreWidth { get; set; } = "";

    [ObservableProperty]
    public partial string RailGap { get; set; }

    [ObservableProperty]
    public partial string CoreGap { get; set; }

    [ObservableProperty]
    public partial string SeamGap { get; set; }

    [ObservableProperty]
    public partial string ThreadGap { get; set; }

    [ObservableProperty]
    public partial string BedWidth { get; set; }

    [ObservableProperty]
    public partial string BedDepth { get; set; }

    [ObservableProperty]
    public partial string BedHeight { get; set; }

    /// <summary>How big it will be, or what is wrong with what was typed.</summary>
    [ObservableProperty]
    public partial string ShapeText { get; private set; } = "";

    /// <summary>The mold from the side, in millimeters.</summary>
    [ObservableProperty]
    public partial IList<Point> Side { get; private set; } = [];

    [ObservableProperty]
    public partial double SideWidth { get; private set; }

    [ObservableProperty]
    public partial double SideHeight { get; private set; }

    /// <summary>The core inside it, once it is made.</summary>
    [ObservableProperty]
    public partial IList<Point> Core { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    public partial bool IsBuilding { get; private set; }

    public bool IsIdle => !IsBuilding;

    [ObservableProperty]
    public partial string Progress { get; private set; } = "";

    [ObservableProperty]
    public partial string Message { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMade), nameof(CanUse), nameof(HasFailed), nameof(ChecksText), nameof(AllChecks))]
    public partial MadeMold? Made { get; private set; }

    public bool HasMade => Made is not null;

    public bool CanUse => Made?.Passed == true;

    public bool HasFailed => Made?.Passed == false;

    public string ChecksText => Made is null ? "" : Made.Passed ? $"It passed all {Made.Checks.Count} checks."
        : "It failed a check, so don't print it. Nothing is saved.\n" + Lines(Made.Checks.Where(c => !c.Passed));

    public string AllChecks => Made is null ? "" : Lines(Made.Checks);

    [ObservableProperty]
    public partial string? TooBig { get; private set; }

    /// <summary>The folder it was last saved in.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SavedText))]
    public partial string? Saved { get; private set; }

    public string SavedText => Saved is null ? "" : "Saved in " + Saved;

    [ObservableProperty]
    public partial bool IsAdding { get; private set; }

    /// <summary>Picks a file or a folder. The view sets them; tests answer in their place.</summary>
    public Func<Task<string?>>? AskForFile { get; set; }

    public Func<Task<string?>>? AskForFolder { get; set; }

    /// <summary>Goes to a print on the Prints page.</summary>
    public Action<PrintItem>? ShowPrint { get; init; }

    [RelayCommand]
    private async Task ChooseFile()
    {
        if (AskForFile is not null && await AskForFile() is { } path)
            await OpenAsync(path);
    }

    /// <summary>A file that was chosen, or dropped on the page.</summary>
    public async Task OpenAsync(string path)
    {
        if (IsBuilding)
            return;
        try
        {
            ShapeFile file = await Task.Run(() => ShapeFile.Open(path));
            IsBall = false;
            Unit = file.Guess;
            File = file;
        }
        catch (Exception exception) when (exception is MoldDesignException or IOException or UnauthorizedAccessException)
        {
            Message = exception.Message;
        }
    }

    [RelayCommand]
    private async Task Build()
    {
        MoldOrder order;
        PrinterBed bed;
        try
        {
            (order, bed) = (Read(), ReadBed());
        }
        catch (MoldDesignException exception)
        {
            Message = exception.Message;
            return;
        }
        _host.Log.UserAction("make a mold");
        Made = null;
        IsBuilding = true;
        Message = Remember(order.Settings, bed) ?? "";
        using var cancel = new CancellationTokenSource();
        _cancel = cancel;
        try
        {
            var progress = new Progress<string>(step => Progress = step + "...");
            MadeMold made = await Task.Run(() => order.Make(progress, cancel.Token), cancel.Token);
            Saved = null;
            TooBig = made.TooBig(bed);
            double half = made.Mold.Dimensions.CoreWidth / 2, middle = SideWidth / 2;
            Core = [new(middle - half, 0), new(middle + half, 0), new(middle + half, SideHeight), new(middle - half, SideHeight)];
            Made = made;
        }
        catch (OperationCanceledException)
        {
            Message = "Canceled.";
        }
        catch (MoldDesignException exception)
        {
            Message = exception.Message;
        }
        catch (Exception exception) when (exception is GeometryException or DllNotFoundException or BadImageFormatException)
        {
            _host.Log.Crashed("making a mold", exception);
            Message = "Something went wrong while making it. The details are in the log.";
        }
        finally
        {
            _cancel = null;
            IsBuilding = false;
            Progress = "";
        }
    }

    [RelayCommand]
    private void Cancel()
    {
        _cancel?.Cancel();
        Progress = "Stopping...";
    }

    [RelayCommand]
    private async Task Save()
    {
        if (Made is not { } made || AskForFolder is null || await AskForFolder() is not { } folder)
            return;
        try
        {
            Saved = await Task.Run(() => made.Save(folder));
            Message = "";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Message = "It couldn't be saved: " + exception.Message;
        }
    }

    [RelayCommand]
    private void ShowSaved()
    {
        if (Saved is not null)
            _host.Shell.ShowInFolder(Saved);
    }

    [RelayCommand]
    private async Task AddToPrints()
    {
        if (Made is not { } made)
            return;
        _host.Log.UserAction("add a mold to the prints");
        IsAdding = true;
        try
        {
            (IReadOnlyList<PrintItem> added, string? problem) = await Task.Run(() => made.AddToAsync(_host.Prints));
            Message = problem ?? "";
            if (added.Count > 0)
                ShowPrint?.Invoke(added[0]);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Message = "It couldn't be added: " + exception.Message;
        }
        finally
        {
            IsAdding = false;
        }
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        // While it is being set up there is no host yet, and nothing to draw.
        if (_host is null || e.PropertyName is null || !Inputs.Contains(e.PropertyName))
            return;
        Made = null;
        Core = [];
        Message = "";
        _ = DrawAsync();
    }

    /// <summary>Draws what is typed now. Reading a big model's outline takes a moment, and only the latest is shown.</summary>
    private async Task DrawAsync()
    {
        int drawing = ++_drawings;
        try
        {
            MoldOrder order = Read();
            double shrinkage = order.Settings.ClayShrinkagePercent;
            (string text, List<Point> side, double width, double height) = await Task.Run(() =>
            {
                Profile outline = order.Outline();
                Profile mold = outline.Scale(1 / (1 - shrinkage / 100));
                double middle = mold.MaxRadius, top = mold.Height;
                List<Point> points = [.. mold.Points.Select(p => new Point(middle + p.R, top - p.Z)), .. mold.Points.Reverse().Select(p => new Point(middle - p.R, top - p.Z))];
                return (MoldOrder.Sizes(outline, shrinkage), points, 2 * middle, top);
            });
            if (drawing == _drawings)
                (ShapeText, SideWidth, SideHeight, Side) = (text, width, height, side);
        }
        catch (MoldDesignException exception)
        {
            if (drawing == _drawings)
                (ShapeText, Side) = (exception.Message, []);
        }
    }

    /// <exception cref="MoldDesignException">Something typed isn't a number, or nothing is chosen.</exception>
    private MoldOrder Read()
    {
        double shrinkage = Number("Clay shrinkage", Shrinkage);
        if (shrinkage is < 0 or > 30)
            throw new MoldDesignException("Clay shrinkage should be between 0 and 30.");
        var settings = new MoldSettings
        {
            ClayShrinkagePercent = shrinkage,
            CoreHalfWidth = string.IsNullOrWhiteSpace(CoreWidth) ? null : Number("The core's width", CoreWidth) / 2,
            RailSideGap = Number("The rail gap", RailGap),
            CoreFaceGap = Number("The core gap", CoreGap),
            SeamGap = Number("The seam gap", SeamGap),
            ThreadGap = Number("The thread gap", ThreadGap),
        };
        if (IsBall)
            return MoldOrder.Ball(Number("The ball's width", BallWidth), Number("The height", BallHeight), settings);
        return File is null ? throw new MoldDesignException("Choose a file first.") : MoldOrder.From(File, Unit, settings);
    }

    private PrinterBed ReadBed() => new(Number("The printer's width", BedWidth), Number("The printer's depth", BedDepth), Number("The printer's height", BedHeight));

    /// <summary>What goes with the clay and the printer is filled in next time. Returns why it couldn't be kept, or null.</summary>
    private string? Remember(MoldSettings settings, PrinterBed bed)
    {
        static double? Changed(double now, double usual) => now == usual ? null : now;
        return _host.Change(s => s with
        {
            Molds = new MoldPreferences
            {
                ShrinkagePercent = settings.ClayShrinkagePercent,
                RailGap = Changed(settings.RailSideGap, Usual.RailSideGap),
                CoreGap = Changed(settings.CoreFaceGap, Usual.CoreFaceGap),
                SeamGap = Changed(settings.SeamGap, Usual.SeamGap),
                ThreadGap = Changed(settings.ThreadGap, Usual.ThreadGap),
                Bed = bed,
            },
        });
    }

    private static double Number(string what, string typed) =>
        double.TryParse(typed, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) && double.IsFinite(number) ? number
            : throw new MoldDesignException(string.IsNullOrWhiteSpace(typed) ? what + " is empty." : $"{what} isn't a number: {typed}");

    private static string Text(double number) => number.ToString("0.###", CultureInfo.InvariantCulture);

    private static string Lines(IEnumerable<CheckResult> checks) => string.Join("\n", checks.Select(c => $"{c.Name}: {c.Detail}"));
}
