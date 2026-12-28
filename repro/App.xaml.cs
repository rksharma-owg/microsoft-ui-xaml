using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.Graphics;

namespace WinUIReview;

public sealed partial class App : Application
{
    private readonly string log = Path.Combine(AppContext.BaseDirectory, "results.txt");
    private Window window = null!;
    private Grid root = null!;

    public App() => InitializeComponent();

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        File.WriteAllText(log, $"Windows {Environment.OSVersion}, {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}{Environment.NewLine}");
        window = new Window();
        root = new Grid();
        window.Content = root;
        window.Activate();
        await Settle();
        await Run("11897 default popup offset moves without resizing", TestPopupCorners);
        File.AppendAllText(log, "DONE" + Environment.NewLine);
        Exit();
    }

    private async Task Run(string name, Func<Task> test)
    {
        root.Children.Clear();
        try
        {
            await test();
            Record($"PASS {name}");
        }
        catch (Exception e)
        {
            Record($"FAIL {name}: 0x{e.HResult:X8} {e.Message}");
        }
    }

    private async Task TestPopupCorners()
    {
        var appWindow = window.AppWindow;
        var area = DisplayArea.GetFromWindowId(appWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        const int width = 420;
        const int height = 190;
        appWindow.MoveAndResize(new RectInt32(area.X + 40, area.Y + 30, width, height));
        var suggestions = Enumerable.Range(1, 20).Select(i => $"Item {i}").ToArray();
        var box = new AutoSuggestBox
        {
            CornerRadius = new CornerRadius(8),
            ItemsSource = suggestions,
            MaxSuggestionListHeight = 120,
            Width = 260,
            VerticalAlignment = VerticalAlignment.Center
        };
        root.Children.Add(box);
        await Settle();
        box.Focus(FocusState.Programmatic);
        box.IsSuggestionListOpen = true;
        await Settle();
        var textbox = Descendant<TextBox>(box, "TextBox");
        var popup = VisualTreeHelper.GetOpenPopupsForXamlRoot(box.XamlRoot).Single();
        var border = Descendant<Border>(popup, "SuggestionsContainer")
            ?? (popup.Child is Border b && b.Name == "SuggestionsContainer" ? b : null)
            ?? Descendant<Border>(popup.Child, "SuggestionsContainer");
        Require(textbox is not null && border is not null, "Could not find the popup and input template parts.");
        var input = textbox!;
        var container = border!;
        Require(container.TransformToVisual(input).TransformPoint(new Point()).Y >= 0,
            "Fixture did not start with a downward popup.");
        Require(input.CornerRadius.TopLeft > 0 && input.CornerRadius.BottomLeft == 0,
            "Downward popup corner control failed.");
        var initial = new Size(container.ActualWidth, container.ActualHeight);
        var previousOffset = popup.VerticalOffset;
        // Exercise the default template's native placement property directly.
        popup.VerticalOffset -= 160;
        await Settle();
        var dy = container.TransformToVisual(input).TransformPoint(new Point()).Y;
        Record($"Popup displacement={dy}, old size={initial}, new size={container.ActualWidth}x{container.ActualHeight}");
        Require(box.IsSuggestionListOpen && dy < 0 && initial == new Size(container.ActualWidth, container.ActualHeight),
            "The native offset did not flip the open popup with unchanged dimensions.");
        Require(input.CornerRadius.TopLeft == 0 && input.CornerRadius.BottomLeft > 0,
            $"Upward popup still has downward corners: {input.CornerRadius}.");

        popup.VerticalOffset = previousOffset;
        await Settle();
        Require(container.TransformToVisual(input).TransformPoint(new Point()).Y >= 0,
            "Restoring the offset did not move the open popup down.");
        Require(input.CornerRadius.TopLeft > 0 && input.CornerRadius.BottomLeft == 0,
            "Returning to downward placement did not update the corners.");

        box.IsSuggestionListOpen = false;
        await Settle();
        Require(input.CornerRadius == new CornerRadius(8), "Closing did not restore the input corners.");
    }

    private static T? Descendant<T>(DependencyObject? parent, string name) where T : FrameworkElement
    {
        if (parent is null) return null;
        if (parent is T candidate && candidate.Name == name) return candidate;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            if (Descendant<T>(VisualTreeHelper.GetChild(parent, i), name) is T child) return child;
        }
        return null;
    }

    private static async Task Settle() => await Task.Delay(600);

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private void Record(string value) => File.AppendAllText(log, value + Environment.NewLine);
}
