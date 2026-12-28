using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Markup;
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
        await Run("11897 transform-only popup flip without resizing", TestPopupCorners);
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
        const int height = 340;
        appWindow.MoveAndResize(new RectInt32(area.X + 40, area.Y + 30, width, height));
        var inputRadius = new CornerRadius(8);
        var popupRadius = new CornerRadius(6);
        var box = new AutoSuggestBox
        {
            CornerRadius = inputRadius,
            Width = 240,
            VerticalAlignment = VerticalAlignment.Center,
            ItemsSource = new[] { "One", "Two" },
            Template = (ControlTemplate)XamlReader.Load(@"
                        <ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
                                         xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
                                         TargetType='AutoSuggestBox'>
                            <Grid x:Name='LayoutRoot'>
                                <TextBox x:Name='TextBox' CornerRadius='{TemplateBinding CornerRadius}'/>
                                <Popup x:Name='SuggestionsPopup'>
                                    <Border x:Name='SuggestionsContainer' Height='80'>
                                        <Border.RenderTransform>
                                            <TranslateTransform x:Name='UpwardTransform'/>
                                        </Border.RenderTransform>
                                        <ListView x:Name='SuggestionsList'/>
                                    </Border>
                                </Popup>
                            </Grid>
                        </ControlTemplate>")
        };
        box.Resources["OverlayCornerRadius"] = popupRadius;
        AutoSuggestBoxHelper.SetKeepInteriorCornersSquare(box, true);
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
        var translation = (TranslateTransform)container.RenderTransform;
        var initial = new Size(container.ActualWidth, container.ActualHeight);
        Require(initial.Width > 0 && initial.Height > 0, "Popup has no measured size.");
        var openedAbove = RelativeY() < 0;
        CheckCorners(openedAbove, "initial opening");

        await Flip(!openedAbove);
        await Flip(openedAbove);

        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        popup.Closed += OnClosed;
        try
        {
            box.IsSuggestionListOpen = false;
            await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Require(input.CornerRadius == inputRadius && container.CornerRadius == popupRadius,
                "The Closed event did not restore the corners.");
            Record("Popup.Closed was delivered and both corner radii were restored.");
        }
        finally
        {
            popup.Closed -= OnClosed;
        }

        void OnClosed(object sender, object args) => closed.TrySetResult();

        translation.Y += 12;
        await Settle();
        Require(input.CornerRadius == inputRadius && container.CornerRadius == popupRadius,
            "A transform change on the closed popup changed the restored corners.");

        box.IsSuggestionListOpen = true;
        await Settle();
        var reopenedAbove = RelativeY() < 0;
        CheckCorners(reopenedAbove, "reopening");
        await Flip(!reopenedAbove);
        box.IsSuggestionListOpen = false;

        double RelativeY() => container.TransformToVisual(input).TransformPoint(new Point()).Y;

        async Task Flip(bool above)
        {
            translation.Y += (above ? -100 : 40) - RelativeY();
            await Settle();
            var displacement = RelativeY();
            var size = new Size(container.ActualWidth, container.ActualHeight);
            Record($"Transform flip: relative Y={displacement}, size={size}, input={input.CornerRadius}, border={container.CornerRadius}");
            Require(box.IsSuggestionListOpen && (displacement < 0) == above && size == initial,
                "The test did not flip the open popup at its original size.");
            CheckCorners(above, "transform flip");
        }

        void CheckCorners(bool above, string stage)
        {
            var expectedInput = above ? new CornerRadius(0, 0, 8, 8) : new CornerRadius(8, 8, 0, 0);
            var expectedPopup = above ? new CornerRadius(6, 6, 0, 0) : new CornerRadius(0, 0, 6, 6);
            Require(input.CornerRadius == expectedInput && container.CornerRadius == expectedPopup,
                $"Unexpected corners after {stage}: input={input.CornerRadius}, popup={container.CornerRadius}.");
        }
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
